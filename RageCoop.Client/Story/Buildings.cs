using GTA;
using GTA.Math;
using GTA.Native;
using RageCoop.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using Interior = RageCoop.Core.Interior;

namespace RageCoop.Client
{
    /// <summary>
    /// Which doors are locked, which interiors exist and what's inside depends on the progress in each player's own save.
    /// Followers see the leader's instead, so they can go wherever the leader can.
    /// </summary>
    internal static class Buildings
    {
        private const int Unlocked = 0;
        /// <summary>If the game keeps undoing a change, it has its reasons.</summary>
        private const int MaxAttempts = 3;
        /// <summary>How long a door stays open for us after we or the leader walked away from it.</summary>
        private const int NearDoorMs = 10000;

        private static readonly int _setCount = StoryBuildings.Furnished.Sum(x => x.Sets.Length);
        private static readonly Dictionary<int, int> _doors = new Dictionary<int, int>();
        /// <summary>Doors next to us and the leader, with the time we last checked.</summary>
        private static readonly Dictionary<int, int> _near = new Dictionary<int, int>();
        /// <summary>Unlocked doors that have no ID: model and place.</summary>
        private static readonly HashSet<KeyValuePair<int, Vector3>> _loose = new HashSet<KeyValuePair<int, Vector3>>();
        private static readonly Dictionary<int, InteriorState> _interiors = new Dictionary<int, InteriorState>();
        private static readonly Dictionary<int, bool> _sets = new Dictionary<int, bool>();
        private static readonly Dictionary<int, int> _attempts = new Dictionary<int, int>();

        #region LEADER
        public static byte[] OpenDoors() => StoryWorld.Pack(StoryBuildings.Doors.Select(x => IsRegistered(x) && !StoryRules.IsLocked(DoorState(x))).ToArray());
        public static byte[] Interiors() => StoryBuildings.Interiors.Select(x => (byte)StateOf(Find(x))).ToArray();
        public static byte[] Sets()
        {
            var result = new List<byte>(_setCount);
            foreach (var i in StoryBuildings.Furnished)
            {
                var handle = Find(i);
                foreach (var s in i.Sets) { result.Add((byte)(handle == 0 ? SetState.Unknown : IsSetOn(handle, s) ? SetState.On : SetState.Off)); }
            }
            return result.ToArray();
        }
        #endregion

        #region FOLLOWER
        public static void Follow(Packets.WorldState leader)
        {
            FollowDoors(leader.OpenDoors);
            FollowInteriors(leader.Interiors);
            FollowSets(leader.Sets);
        }

        /// <summary>The leader's rooms changed, so what the game refused before may work now.</summary>
        public static void TryAgain() => _attempts.Clear();

        private static void FollowDoors(byte[] open)
        {
            for (int i = 0; i < StoryBuildings.Doors.Length; i++)
            {
                var door = StoryBuildings.Doors[i];
                if (StoryWorld.IsActive(open, i)) { Unlock(door); }
                else if (_doors.ContainsKey(door) && !IsNear(door)) { Lock(door); }
            }
            // Doors that only a mission knows
            foreach (var door in _doors.Keys.Where(x => !StoryBuildings.Doors.Contains(x) && !IsNear(x)).ToArray()) { Lock(door); }
        }

        private static bool IsNear(int door) => _near.TryGetValue(door, out var at) && Environment.TickCount - at < NearDoorMs;

        private static void Unlock(int door)
        {
            if (!IsRegistered(door)) { return; }
            var state = DoorState(door);
            if (!StoryRules.IsLocked(state)) { return; }
            if (!_doors.ContainsKey(door)) { _doors[door] = state; }
            Function.Call(Hash.DOOR_SYSTEM_SET_DOOR_STATE, door, Unlocked, false, true);
        }

        private static void Lock(int door)
        {
            if (IsRegistered(door)) { Function.Call(Hash.DOOR_SYSTEM_SET_DOOR_STATE, door, _doors[door], false, true); }
            _doors.Remove(door);
        }

        /// <summary>
        /// Missions often lock a door behind the leader, or use doors of their own. Whoever comes along gets in.
        /// </summary>
        public static unsafe void OpenForUs(Prop prop, Vector3 rest)
        {
            var model = prop.Model.Hash;
            int hash;
            if (Function.Call<bool>(Hash.DOOR_SYSTEM_FIND_EXISTING_DOOR, rest.X, rest.Y, rest.Z, model, &hash))
            {
                _near[hash] = Environment.TickCount;
                Unlock(hash);
                return;
            }
            int locked = 0;
            float heading = 0;
            Function.Call(Hash.GET_STATE_OF_CLOSEST_DOOR_OF_TYPE, model, rest.X, rest.Y, rest.Z, &locked, &heading);
            if ((locked & 1) == 0) { return; }
            _loose.Add(new KeyValuePair<int, Vector3>(model, rest));
            Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, model, rest.X, rest.Y, rest.Z, false, 0f, false);
        }

        private static void FollowInteriors(byte[] states)
        {
            for (int i = 0; i < Math.Min(states.Length, StoryBuildings.Interiors.Length); i++)
            {
                var wanted = (InteriorState)states[i];
                if (wanted == InteriorState.Unknown) { continue; }
                var handle = Find(StoryBuildings.Interiors[i]);
                var mine = StateOf(handle);
                if (mine == InteriorState.Unknown || mine == wanted) { continue; }
                // Never take away the room we're standing in
                if ((wanted & ~mine) != 0 && Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, Main.P.Handle) == handle) { continue; }
                if (!_interiors.ContainsKey(i)) { _interiors[i] = mine; }
                CrashTrail.Note($"Interior {StoryBuildings.Interiors[i].Type}: {mine} -> {wanted}");
                Apply(handle, wanted);
            }
        }

        private static void Apply(int interior, InteriorState state)
        {
            Function.Call(Hash.DISABLE_INTERIOR, interior, (state & InteriorState.Disabled) != 0);
            Function.Call(Hash.CAP_INTERIOR, interior, (state & InteriorState.Capped) != 0);
        }

        private static void FollowSets(byte[] states)
        {
            var n = 0;
            foreach (var i in StoryBuildings.Furnished)
            {
                var handle = Find(i);
                var changed = false;
                foreach (var s in i.Sets)
                {
                    var index = n++;
                    if (handle == 0 || index >= states.Length || states[index] == (byte)SetState.Unknown) { continue; }
                    var wanted = states[index] == (byte)SetState.On;
                    var mine = IsSetOn(handle, s);
                    if (mine == wanted) { _attempts.Remove(index); continue; }
                    _attempts.TryGetValue(index, out var attempts);
                    if (attempts >= MaxAttempts) { continue; }
                    _attempts[index] = attempts + 1;
                    if (!_sets.ContainsKey(index)) { _sets[index] = mine; }
                    SetOn(handle, s, wanted);
                    changed = true;
                }
                if (changed) { Function.Call(Hash.REFRESH_INTERIOR, handle); }
            }
        }

        /// <summary>Back to our own story.</summary>
        public static void Reset()
        {
            foreach (var d in _doors.Keys.ToArray()) { Lock(d); }
            foreach (var d in _loose) { Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, d.Key, d.Value.X, d.Value.Y, d.Value.Z, true, 0f, false); }
            foreach (var i in _interiors)
            {
                var handle = Find(StoryBuildings.Interiors[i.Key]);
                if (handle != 0 && Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, Main.P.Handle) != handle) { Apply(handle, i.Value); }
            }
            var n = 0;
            foreach (var i in StoryBuildings.Furnished)
            {
                var handle = Find(i);
                var changed = false;
                foreach (var s in i.Sets)
                {
                    if (_sets.TryGetValue(n++, out var original) && handle != 0) { SetOn(handle, s, original); changed = true; }
                }
                if (changed) { Function.Call(Hash.REFRESH_INTERIOR, handle); }
            }
            _doors.Clear();
            _near.Clear();
            _loose.Clear();
            _interiors.Clear();
            _sets.Clear();
            _attempts.Clear();
        }
        #endregion

        private static bool IsRegistered(int door) => Function.Call<bool>(Hash.IS_DOOR_REGISTERED_WITH_SYSTEM, door);
        private static int DoorState(int door) => Function.Call<int>(Hash.DOOR_SYSTEM_GET_DOOR_STATE, door);

        private static int Find(Interior i) => Function.Call<int>(Hash.GET_INTERIOR_AT_COORDS_WITH_TYPE, i.Position.X, i.Position.Y, i.Position.Z, i.Type);
        private static InteriorState StateOf(int handle)
        {
            if (handle == 0) { return InteriorState.Unknown; }
            return InteriorState.Known
                | (Function.Call<bool>(Hash.IS_INTERIOR_DISABLED, handle) ? InteriorState.Disabled : 0)
                | (Function.Call<bool>(Hash.IS_INTERIOR_CAPPED, handle) ? InteriorState.Capped : 0);
        }
        private static bool IsSetOn(int interior, string set) => Function.Call<bool>(Hash.IS_INTERIOR_ENTITY_SET_ACTIVE, interior, set);
        private static void SetOn(int interior, string set, bool on) =>
            Function.Call(on ? Hash.ACTIVATE_INTERIOR_ENTITY_SET : Hash.DEACTIVATE_INTERIOR_ENTITY_SET, interior, set);
    }
}
