using GTA;
using GTA.Math;
using GTA.Native;
using Lidgren.Network;
using RageCoop.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// Shows followers what the leader's missions did to the world, e.g. a collapsed house, and puts their
    /// own world back afterwards.
    /// </summary>
    internal static class WorldMirror
    {
        private const int BreakInterval = 250, PieceInterval = 1000, ResendInterval = 5000;
        private const float LeaderNear = 250;
        /// <summary>If the game keeps undoing a change, it has its reasons.</summary>
        private const int MaxAttempts = 3;

        private static int _lastBreaks, _lastPieces, _lastSend;
        private static byte[] _pieces = new byte[0], _doors = new byte[0], _interiors = new byte[0], _sets = new byte[0];
        private static readonly byte[] _stages = new byte[StoryWorld.Breakables.Length];
        private static bool _changed;

        private static Packets.WorldState _leader;
        /// <summary>Map pieces we changed, and whether they were there before.</summary>
        private static readonly Dictionary<int, bool> _original = new Dictionary<int, bool>();
        private static readonly Dictionary<int, int> _attempts = new Dictionary<int, int>();
        private static readonly HashSet<int> _broken = new HashSet<int>();

        #region LEADER
        public static void Lead()
        {
            var now = Environment.TickCount;
            if (now - _lastBreaks > BreakInterval)
            {
                _lastBreaks = now;
                for (int i = 0; i < _stages.Length; i++)
                {
                    // Out of sight it isn't loaded. What we knew still counts.
                    if (!TryFind(i, LeaderNear, out var handle, out var state)) { continue; }
                    var stage = (byte)StoryWorld.StageOf(state);
                    if (_stages[i] == stage) { continue; }
                    _stages[i] = stage;
                    _changed = true;
                }
            }
            if (now - _lastPieces > PieceInterval)
            {
                _lastPieces = now;
                var pieces = StoryWorld.Pack(StoryWorld.MapPieces.Select(IsActive).ToArray());
                Update(ref _pieces, pieces);
                Update(ref _doors, Buildings.OpenDoors());
                Update(ref _interiors, Buildings.Interiors());
                Update(ref _sets, Buildings.Sets());
            }
            if (_pieces.Length == 0 || (!_changed && now - _lastSend < ResendInterval)) { return; }
            _changed = false;
            _lastSend = now;
            Networking.SendSync(new Packets.WorldState
            {
                SenderID = Main.LocalPlayerID, MapPieces = _pieces, Stages = _stages, OpenDoors = _doors, Interiors = _interiors, Sets = _sets
            }, ConnectionChannel.SyncEvents, NetDeliveryMethod.ReliableOrdered);
        }
        private static void Update(ref byte[] old, byte[] now)
        {
            if (now.SequenceEqual(old)) { return; }
            old = now;
            _changed = true;
        }
        #endregion

        #region FOLLOWER
        public static void Receive(Packets.WorldState p)
        {
            // Pieces that changed for the leader get a fresh start
            for (int i = 0; _leader != null && i < StoryWorld.MapPieces.Length; i++)
            {
                if (StoryWorld.IsActive(_leader.MapPieces, i) != StoryWorld.IsActive(p.MapPieces, i)) { _attempts.Remove(i); }
            }
            if (_leader == null || !_leader.Sets.SequenceEqual(p.Sets)) { Buildings.TryAgain(); }
            _leader = p;
        }

        public static void Follow()
        {
            var now = Environment.TickCount;
            if (_leader == null || now - _lastBreaks < BreakInterval || !MapView.IsNormalPlay) { return; } // Not under a scene, e.g. while changing clothes
            _lastBreaks = now;
            var breaking = false;
            for (int i = 0; i < Math.Min(_stages.Length, _leader.Stages.Length); i++)
            {
                if (!TryFind(i, float.MaxValue, out var handle, out var state)) { continue; }
                var next = StoryWorld.Follow((BreakStage)_leader.Stages[i], state, _broken.Contains(i));
                if (next != 0)
                {
                    _broken.Add(i);
                    CrashTrail.Note($"{StoryWorld.Breakables[i].Name}: {state} -> {next}");
                    Function.Call(Hash.SET_STATE_OF_RAYFIRE_MAP_OBJECT, handle, next);
                }
                breaking |= StoryWorld.StageOf(state) == BreakStage.Breaking || StoryWorld.StageOf(state) == BreakStage.Paused;
            }
            // While something collapses, the game swaps the pieces around it itself
            if (breaking || now - _lastPieces < PieceInterval) { return; }
            _lastPieces = now;
            Buildings.Follow(_leader);
            for (int i = 0; i < StoryWorld.MapPieces.Length; i++)
            {
                var wanted = StoryWorld.IsActive(_leader.MapPieces, i);
                var active = IsActive(StoryWorld.MapPieces[i]);
                if (active == wanted) { continue; }
                _attempts.TryGetValue(i, out var attempts);
                if (attempts >= MaxAttempts) { continue; }
                _attempts[i] = attempts + 1;
                if (!_original.ContainsKey(i)) { _original[i] = active; }
                SetActive(StoryWorld.MapPieces[i], wanted);
            }
        }

        /// <summary>Back to our own story.</summary>
        public static void Reset()
        {
            Buildings.Reset();
            foreach (var o in _original) { SetActive(StoryWorld.MapPieces[o.Key], o.Value); }
            foreach (var i in _broken)
            {
                if (TryFind(i, float.MaxValue, out var handle, out _)) { Function.Call(Hash.SET_STATE_OF_RAYFIRE_MAP_OBJECT, handle, StoryWorld.Reset); }
            }
            _original.Clear();
            _attempts.Clear();
            _broken.Clear();
            _leader = null;
            _pieces = _doors = _interiors = _sets = new byte[0];
            Array.Clear(_stages, 0, _stages.Length);
        }
        #endregion

        private static bool TryFind(int i, float range, out int handle, out int state)
        {
            handle = state = 0;
            var b = StoryWorld.Breakables[i];
            if (b.Position.DistanceTo(Main.PlayerPosition) > range) { return false; }
            handle = Function.Call<int>(Hash.GET_RAYFIRE_MAP_OBJECT, b.Position.X, b.Position.Y, b.Position.Z, b.Radius, b.Name);
            if (!Function.Call<bool>(Hash.DOES_RAYFIRE_MAP_OBJECT_EXIST, handle)) { return false; }
            state = Function.Call<int>(Hash.GET_STATE_OF_RAYFIRE_MAP_OBJECT, handle);
            return true;
        }

        private static bool IsActive(string piece) => Function.Call<bool>(Hash.IS_IPL_ACTIVE, piece);
        private static void SetActive(string piece, bool active)
        {
            CrashTrail.Note((active ? "Map piece on: " : "Map piece off: ") + piece);
            Function.Call(active ? Hash.REQUEST_IPL : Hash.REMOVE_IPL, piece);
        }
    }
}
