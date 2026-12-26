using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using RageCoop.Core;
using System;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// Riding in a vehicle without occupying a seat: either sharing one with a mission character, or standing up in it
    /// to use weapons that GTA doesn't allow from a seat. For the game we are on foot, just fixed to the vehicle, so
    /// all weapons work the usual way and the mission characters keep their places.
    /// </summary>
    internal static class Riding
    {
        public const string SitDict = "veh@std@ps@base", SitAnim = "sit";
        /// <summary>After sharing a seat and fighting, sit down again.</summary>
        private const int SitAgainMs = 2500;
        /// <summary>For seat changes to reach everybody, before we believe that two people are in one seat.</summary>
        private const int ClaimMs = 600;
        private const int HelpMs = 6000;
        /// <summary>Faster than this (m/s), getting off is a jump.</summary>
        private const float JumpSpeed = 5;

        private static readonly string[] _seatBones = { "seat_dside_f", "seat_pside_f", "seat_dside_r", "seat_pside_r", "seat_dside_r1", "seat_pside_r1", "seat_dside_r2", "seat_pside_r2" };
        private static readonly Control[] _blocked =
        {
            Control.Enter, Control.Jump, Control.Sprint, Control.Duck, Control.Cover, Control.MoveLeftRight, Control.MoveUpDown,
            Control.MoveUpOnly, Control.MoveDownOnly, Control.MoveLeftOnly, Control.MoveRightOnly,
            Control.MeleeAttackLight, Control.MeleeAttackHeavy, Control.MeleeAttackAlternate, Control.MeleeAttack1, Control.MeleeAttack2,
        };

        private static Vehicle _vehicle;
        private static int _vehicleID, _seat, _ped;
        private static Vector3 _seatSpot;
        /// <summary>Stood up to fight, as opposed to having no seat.</summary>
        private static bool _onPurpose;
        private static bool _standing;
        private static float _heading;
        private static int _since, _lastFight;
        private static int? _claimedSince;
        private static int _hintedVehicle, _hintUntil;

        public static bool Active => _vehicle != null;
        public static bool Sitting => Active && !_standing;
        public static bool IsOn(Vehicle v) => Active && _vehicle == v;

        /// <summary>Where people sit, in the vehicle's space.</summary>
        public static Vector3 SeatSpot(Vehicle v, int seat)
        {
            if (seat + 1 >= 0 && seat + 1 < _seatBones.Length)
            {
                var bone = v.Bones[_seatBones[seat + 1]];
                if (bone.IsValid) { return v.GetPositionOffset(bone.Position); }
            }
            return new Vector3(seat % 2 == 0 ? 0.4f : -0.4f, -0.9f * ((seat + 1) / 2), 0.1f);
        }

        /// <summary>Somebody else is in this seat in their own game, even if it looks free here.</summary>
        public static SyncedPed ClaimedBy(Vehicle v, int seat)
        {
            var id = EntityPool.GetVehicleByHandle(v.Handle)?.ID;
            if (id == null) { return null; }
            lock (EntityPool.PedsLock)
            {
                // 4: sitting, 5: getting in. Others don't count: we pull them out.
                return EntityPool.PedsByID.Values.FirstOrDefault(c => !c.IsLocal && c.IsFriend && c.Health > 0 && !c.IsRagdoll && c.VehicleID == id && (int)c.Seat == seat
                    && (c.Speed == 4 || c.Speed == 5));
            }
        }

        /// <summary>First passenger seat that is free in everybody's game, or <see cref="SyncRules.NoSeat"/>.</summary>
        public static int FreeSeat(Vehicle v)
        {
            for (int i = 0; i < v.PassengerCapacity; i++)
            {
                if (v.IsSeatFree((VehicleSeat)i) && ClaimedBy(v, i) == null) { return i; }
            }
            return SyncRules.NoSeat;
        }

        public static void Share(Vehicle v)
        {
            // Preferably next to the driver
            Start(v, v.PassengerCapacity > 0 ? 0 : (int)VehicleSeat.Driver, false);
        }

        private static void Start(Vehicle v, int seat, bool onPurpose)
        {
            _vehicle = v;
            _vehicleID = v.GetSyncEntity().ID;
            _seat = seat;
            _seatSpot = SeatSpot(v, seat);
            _onPurpose = onPurpose;
            _standing = false;
            _heading = 0;
            _ped = 0;
            _lastFight = 0;
            _claimedSince = null;
            _since = Environment.TickCount;
            _hintUntil = _since + HelpMs;
            CrashTrail.Note($"Riding on vehicle {_vehicleID}, seat {seat}, standing up: {onPurpose}");
            Main.P.CanRagdoll = false; // Falling over doesn't work while attached
            Main.P.Task.ClearAllImmediately(); // Also takes us out of the seat
        }

        public static void Stop()
        {
            if (Active) { Abandon(); }
        }

        private static void Abandon()
        {
            _vehicle = null;
            if (Main.P?.Exists() != true) { return; }
            Main.P.CanRagdoll = true;
            StopSitting(Main.P);
            if (!Main.P.IsInVehicle()) { Attachments.Detach(Main.P); }
        }

        public static void Tick()
        {
            var p = Main.P;
            if (!Active) { WatchSeat(p); return; }

            // Created again, or merged with another one
            if (!_vehicle.Exists()) { _vehicle = EntityPool.GetVehicleByID(_vehicleID)?.MainVehicle; }
            if (_vehicle?.Exists() != true) { Abandon(); return; }
            if (_vehicle.IsDead || p.IsDead || Game.IsCutsceneActive || StorySync.IsSwitching
                || (Screen.IsFadedOut && Environment.TickCount - _since > 1000)) { GetOff(p); return; }
            var now = Environment.TickCount;
            if (p.IsInVehicle())
            {
                if (now - _since < 300) { p.Task.ClearAllImmediately(); return; }
                Stop(); // A mission gave us a seat
                return;
            }

            foreach (var c in _blocked) { Game.DisableControlThisFrame(c); }
            Function.Call(Hash.SET_GAMEPLAY_CAM_IGNORE_ENTITY_COLLISION_THIS_UPDATE, _vehicle.Handle);
            var typing = Main.MainChat.Focused || Menus.CoopMenu.MenuPool.AreAnyVisible;
            if (!typing && now - _since > 500)
            {
                if (JustPressed(Control.Enter)) { GetOff(p); return; }
                if (_onPurpose && JustPressed(Control.Context)) { SitDown(p); return; }
            }
            if (now < _hintUntil)
            {
                Screen.ShowHelpTextThisFrame(_onPurpose ? "Press ~INPUT_CONTEXT~ to sit down or ~INPUT_ENTER~ to get off."
                    : "You share a seat. Aim to stand up and use any weapon, press ~INPUT_ENTER~ to get off.", false);
            }

            var group = p.Weapons.Current.Group;
            var armed = group != WeaponGroup.Unarmed && group != WeaponGroup.Melee;
            var fighting = armed && !typing && (Pressed(Control.Aim) || Pressed(Control.Attack));
            if (fighting) { _lastFight = now; }
            var standing = _onPurpose || (_lastFight != 0 && now - _lastFight < SitAgainMs);
            var heading = !standing ? 0 : fighting ? SyncRules.HeadingDelta(_vehicle.Heading, GameplayCamera.Rotation.Z) : _heading;

            if (standing != _standing && standing) { StopSitting(p); }
            if (_ped != p.Handle || standing != _standing || Math.Abs(SyncRules.HeadingDelta(_heading, heading)) > 2 || !p.IsAttachedTo(_vehicle))
            {
                _ped = p.Handle;
                _standing = standing;
                _heading = heading;
                var spot = SyncRules.RideSpot(_seatSpot, _vehicle.Model.Dimensions.Item2.Z, _vehicle.IsAircraft, standing);
                Attachments.Attach(p, _vehicle, spot, new Vector3(0, 0, heading), false);
            }
            if (!standing) { Sit(p); }
        }

        /// <summary>While in a normal seat: give it up when somebody else needs it, and offer to stand up.</summary>
        private static void WatchSeat(Ped p)
        {
            var v = p.CurrentVehicle;
            if (v == null || !p.IsSittingInVehicle() || Game.IsCutsceneActive) { _claimedSince = null; return; }
            var now = Environment.TickCount;
            var seat = (int)p.SeatIndex;

            var other = ClaimedBy(v, seat);
            if (other == null || (other.IsPlayer && !WorldSync.OwnerOutranksMe(other))) { _claimedSince = null; }
            else if (_claimedSince == null) { _claimedSince = now; }
            else if (now - _claimedSince.Value > ClaimMs)
            {
                _claimedSince = null;
                var free = FreeSeat(v);
                if (free != SyncRules.NoSeat) { p.SetIntoVehicle(v, (VehicleSeat)free); }
                else { Start(v, seat, false); }
                return;
            }

            if (seat < 0 || !Main.Settings.StandUpInVehicles || v.IsPlane || v.IsTrain || p.IsOnTurretSeat() || !Game.Player.CanControlCharacter) { return; }
            if (_hintedVehicle != v.Handle) { _hintedVehicle = v.Handle; _hintUntil = now + HelpMs; }
            if (now < _hintUntil) { Screen.ShowHelpTextThisFrame("Press ~INPUT_VEH_HORN~ to stand up and use any weapon.", false); }
            if (JustPressed(Control.VehicleHorn) && !Main.MainChat.Focused && !Menus.CoopMenu.MenuPool.AreAnyVisible) { Start(v, seat, true); }
        }

        private static void SitDown(Ped p)
        {
            // Taken meanwhile: share it
            if (!_vehicle.IsSeatFree((VehicleSeat)_seat) || ClaimedBy(_vehicle, _seat) != null) { _onPurpose = false; _lastFight = 0; _hintUntil = Environment.TickCount + HelpMs; return; }
            var v = _vehicle;
            Stop();
            p.SetIntoVehicle(v, (VehicleSeat)_seat);
        }

        public static void GetOff(Ped p)
        {
            var v = _vehicle;
            Stop();
            if (v?.Exists() != true || p.IsDead) { return; }
            var width = v.Model.Dimensions.Item2.X + 0.6f;
            var inside = v.GetOffsetPosition(_seatSpot + new Vector3(0, 0, 0.5f));
            var side = _seatSpot.X < 0 ? -1 : 1;
            var spot = v.GetOffsetPosition(new Vector3(side * width, _seatSpot.Y, _seatSpot.Z + 0.5f));
            if (World.Raycast(inside, spot, IntersectFlags.Map, v).DidHit) { spot = v.GetOffsetPosition(new Vector3(-side * width, _seatSpot.Y, _seatSpot.Z + 0.5f)); }
            p.PositionNoOffset = spot;
            p.Heading = v.Heading;
            if (v.Speed < JumpSpeed) { return; }
            p.Velocity = v.Velocity;
            p.Ragdoll(1500);
        }

        /// <returns>False while the animation is still loading</returns>
        public static bool Sit(Ped p)
        {
            if (!Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, SitDict)) { Function.Call(Hash.REQUEST_ANIM_DICT, SitDict); return false; }
            if (!Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, p.Handle, SitDict, SitAnim, 3))
            {
                Function.Call(Hash.TASK_PLAY_ANIM, p.Handle, SitDict, SitAnim, 8f, -8f, -1, (int)AnimationFlags.Loop, 0f, false, false, false);
            }
            return true;
        }
        public static void StopSitting(Ped p) => Function.Call(Hash.STOP_ANIM_TASK, p.Handle, SitDict, SitAnim, -8f);

        // Some of these are turned off for the game while riding
        private static bool JustPressed(Control c) => Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, (int)c) || Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, (int)c);
        private static bool Pressed(Control c) => Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, (int)c) || Function.Call<bool>(Hash.IS_DISABLED_CONTROL_PRESSED, 0, (int)c);
    }
}
