using GTA;
using GTA.Math;
using GTA.Native;
using Lidgren.Network;
using RageCoop.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace RageCoop.Client
{
    /// <summary>
    /// Syncs world doors: swinging, sliding and garage doors, gates and barriers. The player closest to
    /// one decides its state: their game simulates it normally and sends where it is, everybody else
    /// shows that.
    /// </summary>
    internal static class DoorSync
    {
        private class Door
        {
            public Prop Prop;
            public int Model;
            /// <summary>Where it was when first seen, normally closed.</summary>
            public Vector3 Rest;
            public Vector3 RestAngles;
            public Vector3 LastPosition;
            public Quaternion LastRotation;
            public Vector3 SentPosition;
            public Quaternion SentRotation;
            public int LastMoved;
            public bool Moved;
            /// <summary>The game itself says it's a door. Null while we can't tell.</summary>
            public bool? IsDoor;
            public State Target;
            public bool Froze;
        }

        private class State
        {
            public int Model;
            public Vector3 Rest;
            public Vector3 Position;
            public Quaternion Rotation;
        }

        private const float Range = 30;
        private const float ForgetRange = 45;
        private const int ScanInterval = 500;
        private const int UpdateInterval = 50;
        private const float MatchDistance = 0.5f;
        private const float SlidingMatchDistance = 6;
        private const int MaxPending = 256;

        private static readonly Dictionary<int, Door> _doors = new Dictionary<int, Door>();
        /// <summary>States of doors that aren't loaded here, applied once we get there.</summary>
        private static readonly List<State> _pending = new List<State>();
        private static int _lastScan;
        private static int _lastUpdate;
        /// <summary>
        /// The game has its own class for doors, so all of them share a virtual function table that no
        /// loose object has. 0 until we met a door we're sure about.
        /// </summary>
        private static long _doorClass;

        public static void Reset()
        {
            foreach (var d in _doors.Values) { Release(d); }
            _doors.Clear();
            _pending.Clear();
        }

        public static void Tick()
        {
            var now = Environment.TickCount;
            if (now - _lastScan > ScanInterval)
            {
                _lastScan = now;
                Scan();
            }
            var update = now - _lastUpdate > UpdateInterval;
            if (update) { _lastUpdate = now; }

            Vehicle[] remoteVehicles = null;
            foreach (var d in _doors.Values)
            {
                if (d.IsDoor == false || (!update && d.Target == null && d.IsDoor != true) || !d.Prop.Exists()) { continue; }
                if (SyncRules.IsDoorAuthority(d.Rest, WorldSync.Me, WorldSync.Others))
                {
                    Release(d);
                    if (update) { Observe(d, now); }
                    continue;
                }
                if (d.Target != null) { Follow(d); }
                Remember(d);
                if (d.Target != null || d.IsDoor == true)
                {
                    LetOthersThrough(d, remoteVehicles ?? (remoteVehicles = GetRemoteVehicles()));
                }
            }
        }

        public static void Receive(Packets.DoorSync p)
        {
            var state = new State { Model = p.ModelHash, Rest = p.Rest, Position = p.Position, Rotation = p.Rotation };
            var door = Find(state);
            if (door == null) { AddPending(state); }
            else if (!SyncRules.IsDoorAuthority(door.Rest, WorldSync.Me, WorldSync.Others)) { door.Target = state; }
        }

        private static bool Matches(State s, Door d)
        {
            return s.Rest.DistanceTo(d.Rest) < MatchDistance || s.Position.DistanceTo(d.Rest) < MatchDistance
                || s.Rest.DistanceTo(d.LastPosition) < MatchDistance;
        }

        private static Door Find(State s)
        {
            var same = _doors.Values.Where(d => d.IsDoor != false && d.Model == s.Model).ToArray();
            var match = same.Where(d => Matches(s, d)).OrderBy(d => d.Rest.DistanceTo(s.Rest)).FirstOrDefault();
            if (match != null || s.Position.DistanceTo(s.Rest) < 0.3f) { return match; }
            // It slides, and one of us saw it for the first time while it was open. Only guess if there's one choice.
            var near = same.Where(d => d.Rest.DistanceTo(s.Rest) < SlidingMatchDistance).ToArray();
            return near.Length == 1 ? near[0] : null;
        }

        private static void AddPending(State s)
        {
            _pending.RemoveAll(x => x.Model == s.Model && x.Rest.DistanceTo(s.Rest) < MatchDistance);
            if (_pending.Count >= MaxPending) { _pending.RemoveAt(0); }
            _pending.Add(s);
        }

        #region FINDING DOORS

        private static void Scan()
        {
            foreach (var pair in _doors.ToArray())
            {
                var d = pair.Value;
                var exists = d.Prop.Exists();
                if (exists && d.Rest.DistanceTo(Main.PlayerPosition) < ForgetRange) { continue; }
                _doors.Remove(pair.Key);
                if (d.Target != null) { AddPending(d.Target); }
                if (exists) { Release(d); }
            }

            foreach (var d in _doors.Values)
            {
                if (d.IsDoor == true && StorySync.OpensDoor(d.Rest)) { Buildings.OpenForUs(d.Prop, d.Rest); }
            }

            var props = World.GetNearbyProps(Main.PlayerPosition, Range);
            if (_doorClass == 0) { LearnDoorClass(props); }

            foreach (var prop in props)
            {
                if (_doors.ContainsKey(prop.Handle)) { continue; }
                var d = new Door
                {
                    Prop = prop,
                    Model = prop.Model.Hash,
                    Rest = prop.Position,
                    RestAngles = prop.Rotation,
                    IsDoor = _doorClass != 0 ? ClassOf(prop) == _doorClass
                        // Held items and objects placed by scripts are no doors
                        : prop.IsAttached() || prop.PopulationType == EntityPopulationType.Mission ? false : (bool?)null
                };
                Remember(d);
                _doors.Add(prop.Handle, d);
                if (d.IsDoor == false) { continue; }
                var state = _pending.FirstOrDefault(x => x.Model == d.Model && Matches(x, d));
                if (state != null)
                {
                    _pending.Remove(state);
                    d.Target = state;
                }
            }
        }

        private static long ClassOf(Prop p)
        {
            var address = p.MemoryAddress;
            return address == IntPtr.Zero ? 0 : Marshal.ReadInt64(address);
        }

        /// <summary>Find a door the game's scripts registered as such, and remember its class.</summary>
        private static void LearnDoorClass(Prop[] props)
        {
            foreach (var p in props)
            {
                var pos = p.Position;
                bool registered;
                unsafe
                {
                    int hash;
                    registered = Function.Call<bool>(Hash.DOOR_SYSTEM_FIND_EXISTING_DOOR, pos.X, pos.Y, pos.Z, p.Model.Hash, &hash);
                }
                if (registered && LearnFrom(p, props)) { return; }
            }
        }

        private static bool LearnFrom(Prop door, Prop[] props)
        {
            var c = ClassOf(door);
            // Most objects around are no doors. If they'd all count as one, something is off.
            if (c == 0 || props.Length < 5 || props.Count(x => ClassOf(x) == c) * 2 > props.Length) { return false; }
            _doorClass = c;
            foreach (var d in _doors.Values) { if (d.Prop.Exists()) { d.IsDoor = ClassOf(d.Prop) == c; } }
            Main.Logger.Debug($"Door sync: recognized doors, {_doors.Values.Count(x => x.IsDoor == true)} nearby");
            return true;
        }

        #endregion

        private static void Remember(Door d)
        {
            d.LastPosition = d.SentPosition = d.Prop.Position;
            d.LastRotation = d.SentRotation = d.Prop.Quaternion;
        }

        /// <summary>Watch a door we're in charge of and tell the others when it moves.</summary>
        private static void Observe(Door d, int now)
        {
            var pos = d.Prop.Position;
            var rot = d.Prop.Quaternion;
            if (pos.DistanceTo(d.LastPosition) > 0.02f || SyncRules.RotationDelta(d.LastRotation, rot) > 0.3f)
            {
                if (d.IsDoor == null && !MovesLikeHinge(d, pos))
                {
                    d.IsDoor = false;
                    return;
                }
                d.LastPosition = pos;
                d.LastRotation = rot;
                d.LastMoved = now;
                d.Moved = true;
            }
            if (!d.Moved) { return; }

            var shift = pos.DistanceTo(d.SentPosition);
            var turn = SyncRules.RotationDelta(d.SentRotation, rot);
            var settled = now - d.LastMoved > 250;
            if (shift > 0.03f || turn > 0.75f || (settled && (shift > 0.005f || turn > 0.1f)))
            {
                d.SentPosition = pos;
                d.SentRotation = rot;
                Networking.SendSync(new Packets.DoorSync
                {
                    SenderID = Main.LocalPlayerID,
                    ModelHash = d.Model,
                    Rest = d.Rest,
                    Position = pos,
                    Rotation = rot
                }, ConnectionChannel.SyncEvents, NetDeliveryMethod.ReliableOrdered);
            }
            if (settled) { d.Moved = false; }
        }

        /// <summary>
        /// Before we know the door class: hinged doors turn around a fixed vertical axis, loose objects don't.
        /// </summary>
        private static bool MovesLikeHinge(Door d, Vector3 pos)
        {
            var angles = d.Prop.Rotation;
            return pos.DistanceTo(d.Rest) < 0.05f
                && Math.Abs(SyncRules.HeadingDelta(d.RestAngles.X, angles.X)) < 2
                && Math.Abs(SyncRules.HeadingDelta(d.RestAngles.Y, angles.Y)) < 2;
        }

        /// <summary>Show the state another player sent for a door they're in charge of.</summary>
        private static void Follow(Door d)
        {
            // Frozen, so that our game doesn't open or close it on its own meanwhile
            if (!d.Froze && !d.Prop.IsPositionFrozen)
            {
                d.Prop.IsPositionFrozen = true;
                d.Froze = true;
            }
            var pos = d.Prop.Position;
            var shift = pos.DistanceTo(d.Target.Position);
            if (shift > 0.005f)
            {
                d.Prop.PositionNoOffset = shift < 0.03f ? d.Target.Position : pos + (d.Target.Position - pos) * 0.4f;
            }
            var rot = d.Prop.Quaternion;
            var turn = SyncRules.RotationDelta(rot, d.Target.Rotation);
            if (turn > 0.1f)
            {
                d.Prop.Quaternion = turn < 1 ? d.Target.Rotation : Quaternion.Slerp(rot, d.Target.Rotation, 0.4f);
            }
        }

        /// <summary>Let our game move the door again.</summary>
        private static void Release(Door d)
        {
            d.Target = null;
            if (!d.Froze) { return; }
            d.Froze = false;
            if (!d.Prop.Exists()) { return; }
            d.Prop.IsPositionFrozen = false;
            Function.Call(Hash.ACTIVATE_PHYSICS, d.Prop.Handle);
        }

        private static Vehicle[] GetRemoteVehicles()
        {
            lock (EntityPool.VehiclesLock)
            {
                return EntityPool.VehiclesByID.Values
                    .Where(x => !x.IsLocal && x.MainVehicle?.Exists() == true && x.Position.DistanceTo(Main.PlayerPosition) < ForgetRange + 20)
                    .Select(x => x.MainVehicle).ToArray();
            }
        }

        /// <summary>
        /// Whether something fits through this door is decided in the other player's game. If they got
        /// through there, the door must not stop them here.
        /// </summary>
        private static void LetOthersThrough(Door d, Vehicle[] vehicles)
        {
            foreach (var o in WorldSync.Others)
            {
                if (o.Position.DistanceTo(d.Rest) > 5) { continue; }
                var ped = EntityPool.GetPedByID(o.ID)?.MainPed;
                if (ped?.Exists() == true) { Function.Call(Hash.SET_ENTITY_NO_COLLISION_ENTITY, ped.Handle, d.Prop.Handle, true); }
            }
            foreach (var v in vehicles)
            {
                if (v.Position.DistanceTo(d.Rest) < 15) { Function.Call(Hash.SET_ENTITY_NO_COLLISION_ENTITY, v.Handle, d.Prop.Handle, true); }
            }
        }
    }
}
