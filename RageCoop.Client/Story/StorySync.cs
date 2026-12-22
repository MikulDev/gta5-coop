using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using Lidgren.Network;
using RageCoop.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// Keeps everybody in one story. The host leads: only their game starts story missions. The others
    /// play the same character, see the leader's objectives and can complete simple ones by going there.
    /// </summary>
    internal static class StorySync
    {
        private static readonly PedHash[] _characters = { PedHash.Michael, PedHash.Franklin, PedHash.Trevor };
        private const int SendInterval = 250;
        private const int ResendInterval = 3000;
        private const int JoinOfferMs = 15000;
        private const float JoinOfferDistance = 50;

        private static Player _leader;
        /// <summary>Last we heard from the current leader. Null when leading or when they're not ready yet.</summary>
        private static Packets.StoryState _state;
        private static Packets.StoryState _sent;
        private static int _lastSend, _lastCheck, _lastSwitchRequest, _joinOfferUntil, _lastAct;
        private static bool _toldOwnMission, _toldUnsupported;
        private static Vector3? _tried;
        private static readonly List<Blip> _blips = new List<Blip>();

        public static bool Leading => _leader?.ID == Main.LocalPlayerID;

        #region LIFECYCLE
        public static void Reset()
        {
            StopFollowing();
            ObjectiveProxy.Reset();
            _leader = null;
            _sent = null;
            _toldUnsupported = false;
        }

        /// <summary>Undo everything we changed in our own story.</summary>
        private static void StopFollowing()
        {
            ScriptGlobals.ReleaseSlot();
            ScriptGlobals.EnableTriggers();
            CharacterMatcher.Restore();
            _state = null;
            _joinOfferUntil = 0;
            _tried = null;
            _toldOwnMission = false;
            ShowMarkers(new List<StoryMarker>());
        }

        public static void Tick()
        {
            var leader = PlayerList.Players.Values.ToArray().FirstOrDefault(x => x.IsHost);
            if (leader == null) { return; } // The server hasn't told yet
            if (leader.ID != _leader?.ID)
            {
                StopFollowing();
                _leader = leader;
                _sent = null;
                Main.Logger.Info($"Story: {leader.Username} leads");
                Notification.PostTicker(Leading ? "~g~This is your story.~s~ Missions you start are shared." : $"This is ~h~{leader.Username}~h~'s story. They start the missions.", false);
                if (!Leading) { SaveBackup.Create(); }
            }
            if (Leading) { Lead(); }
            else { Follow(); }
        }
        #endregion

        #region LEADER
        private static void Lead()
        {
            ObjectiveProxy.Tick();
            var now = Environment.TickCount;
            if (now - _lastCheck < SendInterval || ObjectiveProxy.Away) { return; }
            _lastCheck = now;
            var state = new Packets.StoryState
            {
                SenderID = Main.LocalPlayerID,
                InMission = Game.IsMissionActive || ScriptGlobals.StoryMissionRunning,
                Switching = IsSwitching,
                Character = Main.P.Model.Hash,
            };
            if (state.InMission) { state.Markers = CollectMarkers(); }
            // Repeated now and then for players who just joined
            if (_sent != null && now - _lastSend < ResendInterval && _sent.InMission == state.InMission && _sent.Switching == state.Switching
                && _sent.Character == state.Character && StoryRules.SameMarkers(_sent.Markers, state.Markers)) { return; }
            _sent = state;
            _lastSend = now;
            Networking.SendSync(state, ConnectionChannel.SyncEvents, NetDeliveryMethod.ReliableOrdered);
        }

        private static List<StoryMarker> CollectMarkers()
        {
            var ours = new HashSet<int>();
            foreach (var p in PlayerList.Players.Values.ToArray())
            {
                if (p.FakeBlip != null) { ours.Add(p.FakeBlip.Handle); }
                var blip = EntityPool.GetPedByID(p.ID)?.PedBlip;
                if (blip != null) { ours.Add(blip.Handle); }
            }
            var result = new List<StoryMarker>();
            foreach (var b in World.GetAllBlips(BlipSprite.Standard))
            {
                if (ours.Contains(b.Handle) || result.Count == Packets.StoryState.MaxMarkers) { continue; }
                const int coordinate = 4; // Others are attached to something
                var type = Function.Call<int>(Hash.GET_BLIP_INFO_ID_TYPE, b.Handle);
                result.Add(new StoryMarker { Position = b.Position, Color = (byte)(int)b.Color, IsPoint = type == coordinate });
            }
            return result;
        }
        #endregion

        #region FOLLOWER
        private static void Follow()
        {
            if (!ScriptGlobals.Supported && !_toldUnsupported)
            {
                _toldUnsupported = true;
                Notification.PostTicker("~y~Your game version is unknown to this mod. Your own missions can't be blocked, so please don't start any.", false);
            }

            var ownMission = Game.IsMissionActive || ScriptGlobals.StoryMissionRunning;
            if (ownMission)
            {
                if (!_toldOwnMission)
                {
                    _toldOwnMission = true;
                    Notification.PostTicker($"~y~You're still in a mission of your own. Finish or quit it to join ~h~{_leader.Username}~h~'s story.", false);
                }
                ShowMarkers(new List<StoryMarker>());
                return;
            }
            _toldOwnMission = false;

            var now = Environment.TickCount;
            if (now - _lastCheck > 200)
            {
                _lastCheck = now;
                ScriptGlobals.DisableTriggers();
                // The game only notices a new character while the slot is free
                if (_state?.InMission == true && !Main.P.IsDead && !CharacterMatcher.Busy) { ScriptGlobals.HoldSlot(); }
                else { ScriptGlobals.ReleaseSlot(); }
            }
            ScriptGlobals.DisableSwitchThisFrame();
            if (_state == null) { return; }

            if (Game.IsControlJustPressed(Control.CharacterWheel) && now - _lastSwitchRequest > 5000 && !_state.InMission)
            {
                _lastSwitchRequest = now;
                Send(StoryActionType.WantsSwitch, _leader.ID, default);
                Notification.PostTicker($"Asked ~h~{_leader.Username}~h~ to switch characters.", false);
            }
            if (!_state.Switching && _characters.Contains((PedHash)_state.Character)) { CharacterMatcher.Match(_state.Character); }
            OfferToJoin(now);
            HelpWithObjectives(now);
        }

        private static void OfferToJoin(int now)
        {
            if (_joinOfferUntil == 0 || _state.Switching) { return; }
            var target = LeaderPosition;
            if (now > _joinOfferUntil || target == default(Vector3) || target.DistanceTo(Main.PlayerPosition) < JoinOfferDistance) { _joinOfferUntil = 0; return; }
            if (!CanAct) { return; }
            Screen.ShowHelpTextThisFrame($"{_leader.Username} switched characters. Press ~INPUT_CONTEXT~ to join them.", false);
            if (!Game.IsControlJustPressed(Control.Context)) { return; }
            _joinOfferUntil = 0;
            _lastAct = now;
            Teleport.To(target);
        }

        private static void HelpWithObjectives(int now)
        {
            if (!_state.InMission) { return; }
            foreach (var m in _state.Markers)
            {
                if (m.IsPoint && m.Position.DistanceTo(Main.PlayerPosition) < 60)
                {
                    World.DrawMarker(MarkerType.Cylinder, m.Position - new Vector3(0, 0, 1), default, default, new Vector3(1.5f, 1.5f, 1), Color.FromArgb(100, 240, 200, 80));
                }
            }
            if (now - _lastAct < 2000 || !CanAct || Main.P.IsInVehicle()) { return; }
            var i = StoryRules.FindObjective(_state.Markers, Main.PlayerPosition, StoryRules.ActRange);
            if (i < 0) { return; }
            if (!StoryRules.Arrives(Main.PlayerPosition, LeaderPosition, _state.Markers[i].Position, ref _tried))
            {
                Screen.ShowHelpTextThisFrame($"Press ~INPUT_CONTEXT~ to do this for {_leader.Username}.", false);
                if (!Game.IsControlJustPressed(Control.Context)) { return; }
                _tried = _state.Markers[i].Position;
            }
            _lastAct = now;
            Send(StoryActionType.CompleteObjective, _leader.ID, _state.Markers[i].Position);
        }

        private static bool CanAct => !Main.MainChat.Focused && !Menus.CoopMenu.MenuPool.AreAnyVisible && !Main.P.IsDead && Game.Player.CanControlCharacter;

        private static void ShowMarkers(List<StoryMarker> markers)
        {
            while (_blips.Count > markers.Count)
            {
                _blips[_blips.Count - 1]?.Delete();
                _blips.RemoveAt(_blips.Count - 1);
            }
            for (int i = 0; i < markers.Count; i++)
            {
                if (i == _blips.Count) { _blips.Add(null); }
                if (_blips[i]?.Exists() != true)
                {
                    _blips[i] = World.CreateBlip(markers[i].Position);
                    if (_blips[i] == null) { continue; }
                    _blips[i].Name = "Objective";
                }
                _blips[i].Position = markers[i].Position;
                _blips[i].Color = (BlipColor)markers[i].Color;
            }
        }
        #endregion

        #region NETWORK
        public static void Receive(Packets.StoryState p)
        {
            if (Leading || p.SenderID != _leader?.ID) { return; }
            var before = _state;
            _state = p;
            ShowMarkers(p.Markers);
            if (before == null) { return; }
            if (!before.InMission && p.InMission) { Notification.PostTicker($"~h~{_leader.Username}~h~ started a mission.", false); }
            if (before.InMission && !p.InMission) { Notification.PostTicker("The mission is over.", false); }
            if (before.Character != p.Character && _characters.Contains((PedHash)p.Character)) { _joinOfferUntil = Environment.TickCount + JoinOfferMs; }
            // The offer only starts counting once the leader has arrived
            else if (p.Switching && _joinOfferUntil != 0) { _joinOfferUntil = Environment.TickCount + JoinOfferMs; }
        }

        public static void Receive(Packets.StoryAction p)
        {
            if (p.TargetID != Main.LocalPlayerID) { return; }
            var name = PlayerList.GetPlayer(p.SenderID)?.Username ?? "Somebody";
            switch (p.Action)
            {
                case StoryActionType.CompleteObjective:
                    if (Leading) { ObjectiveProxy.Request(p.SenderID, p.Position); }
                    break;
                case StoryActionType.WantsSwitch:
                    if (Leading) { Notification.PostTicker($"~h~{name}~h~ would like to switch characters.", false); }
                    break;
                case StoryActionType.Refused:
                    Notification.PostTicker($"~y~{name} is busy or this objective needs them.", false);
                    break;
            }
        }

        public static void Send(StoryActionType action, int target, Vector3 position)
        {
            Networking.SendSync(new Packets.StoryAction { SenderID = Main.LocalPlayerID, TargetID = target, Action = action, Position = position },
                ConnectionChannel.SyncEvents, NetDeliveryMethod.ReliableOrdered);
        }
        #endregion

        public static bool IsSwitching => Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS);

        private static Vector3 LeaderPosition
        {
            get
            {
                var ped = EntityPool.GetPedByID(_leader.ID);
                return ped != null && ped.LastFullSynced > 0 ? ped.Position : _leader.Position;
            }
        }
    }

    /// <summary>Copies the story saves once per day before the shared story touches anything.</summary>
    internal static class SaveBackup
    {
        public static void Create()
        {
            try
            {
                var profiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Rockstar Games", "GTA V", "Profiles");
                var target = Path.Combine(Main.Settings.DataDirectory, "SaveBackups", DateTime.Now.ToString("yyyy-MM-dd"));
                if (!Directory.Exists(profiles) || Directory.Exists(target)) { return; }
                foreach (var file in Directory.GetFiles(profiles, "SGTA5*", SearchOption.AllDirectories))
                {
                    var to = Path.Combine(target, Path.GetFileName(Path.GetDirectoryName(file)));
                    Directory.CreateDirectory(to);
                    File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
                }
                Main.Logger.Info("Story: backed up the saves to " + target);
            }
            catch (Exception ex) { Main.Logger.Error("Story: could not back up the saves", ex); }
        }
    }
}
