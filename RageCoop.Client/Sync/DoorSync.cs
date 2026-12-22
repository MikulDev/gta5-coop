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
    /// Syncs hinged world doors. The player closest to a door decides its state: their game simulates it
    /// normally and sends the angle, everybody else shows that angle.
    /// </summary>
    internal static class DoorSync
    {
        private class Door
        {
            public Prop Prop;
            public int Model;
            public Vector3 Position;
            public Vector3 Rotation;
            public float LastHeading;
            public float SentHeading;
            public int LastMoved;
            public bool Moved;
            /// <summary>It moved like something that isn't on a hinge.</summary>
            public bool Ignored;
            public float? Target;
        }

        private class State
        {
            public int Model;
            public Vector3 Position;
            public float Heading;
        }

        private const float Range = 15;
        private const float ForgetRange = 25;
        private const int ScanInterval = 500;
        private const int UpdateInterval = 50;
        private const float MatchDistance = 0.5f;
        private const int MaxPending = 256;

        private static readonly Dictionary<int, Door> _doors = new Dictionary<int, Door>();
        /// <summary>States of doors that aren't loaded here, applied once we get there.</summary>
        private static readonly List<State> _pending = new List<State>();
        private static int _lastScan;
        private static int _lastUpdate;

        public static void Reset()
        {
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

            foreach (var d in _doors.Values)
            {
                if (d.Ignored || (!update && d.Target == null) || !d.Prop.Exists()) { continue; }
                if (SyncRules.IsDoorAuthority(d.Position, WorldSync.Me, WorldSync.Others))
                {
                    d.Target = null;
                    if (update) { Observe(d, now); }
                }
                else if (d.Target != null)
                {
                    Follow(d);
                }
                else
                {
                    d.LastHeading = d.SentHeading = d.Prop.Heading;
                }
            }
        }

        public static void Receive(Packets.DoorSync p)
        {
            var door = _doors.Values.FirstOrDefault(x => x.Model == p.ModelHash && x.Position.DistanceTo(p.Position) < MatchDistance);
            if (door != null)
            {
                if (!SyncRules.IsDoorAuthority(door.Position, WorldSync.Me, WorldSync.Others)) { door.Target = p.Heading; }
                return;
            }
            Remember(p.ModelHash, p.Position, p.Heading);
        }

        private static void Remember(int model, Vector3 position, float heading)
        {
            var state = _pending.FirstOrDefault(x => x.Model == model && x.Position.DistanceTo(position) < MatchDistance);
            if (state == null)
            {
                if (_pending.Count >= MaxPending) { _pending.RemoveAt(0); }
                _pending.Add(state = new State { Model = model, Position = position });
            }
            state.Heading = heading;
        }

        private static void Scan()
        {
            foreach (var pair in _doors.ToArray())
            {
                var d = pair.Value;
                if (d.Prop.Exists() && d.Position.DistanceTo(Main.PlayerPosition) < ForgetRange) { continue; }
                _doors.Remove(pair.Key);
                if (d.Target != null) { Remember(d.Model, d.Position, d.Target.Value); }
            }
            foreach (var prop in World.GetNearbyProps(Main.PlayerPosition, Range))
            {
                if (_doors.ContainsKey(prop.Handle)) { continue; }
                var heading = prop.Heading;
                var d = new Door
                {
                    Prop = prop,
                    Model = prop.Model.Hash,
                    Position = prop.Position,
                    Rotation = prop.Rotation,
                    LastHeading = heading,
                    SentHeading = heading,
                    // Held items and objects placed by scripts are no doors
                    Ignored = prop.IsAttached() || prop.PopulationType == EntityPopulationType.Mission
                };
                _doors.Add(prop.Handle, d);
                if (d.Ignored) { continue; }
                var state = _pending.FirstOrDefault(x => x.Model == d.Model && x.Position.DistanceTo(d.Position) < MatchDistance);
                if (state != null)
                {
                    _pending.Remove(state);
                    d.Target = state.Heading;
                }
            }
        }

        /// <summary>Watch a door we're in charge of and tell the others when it turns.</summary>
        private static void Observe(Door d, int now)
        {
            var heading = d.Prop.Heading;
            if (Math.Abs(SyncRules.HeadingDelta(d.LastHeading, heading)) > 0.3f)
            {
                // Doors turn around a fixed vertical axis. Anything else that moved is just a loose object.
                var rot = d.Prop.Rotation;
                if (d.Prop.Position.DistanceTo(d.Position) > 0.05f
                    || Math.Abs(SyncRules.HeadingDelta(d.Rotation.X, rot.X)) > 2
                    || Math.Abs(SyncRules.HeadingDelta(d.Rotation.Y, rot.Y)) > 2)
                {
                    d.Ignored = true;
                    return;
                }
                d.LastHeading = heading;
                d.LastMoved = now;
                d.Moved = true;
            }
            if (!d.Moved) { return; }

            var unsent = Math.Abs(SyncRules.HeadingDelta(d.SentHeading, heading));
            var settled = now - d.LastMoved > 250;
            if (unsent > 0.75f || (settled && unsent > 0.05f))
            {
                d.SentHeading = heading;
                Networking.SendSync(new Packets.DoorSync
                {
                    SenderID = Main.LocalPlayerID,
                    ModelHash = d.Model,
                    Position = d.Position,
                    Heading = heading
                }, ConnectionChannel.SyncEvents, NetDeliveryMethod.ReliableOrdered);
            }
            if (settled) { d.Moved = false; }
        }

        /// <summary>Show the state another player sent for a door they're in charge of.</summary>
        private static void Follow(Door d)
        {
            var heading = d.Prop.Heading;
            var diff = SyncRules.HeadingDelta(heading, d.Target.Value);
            if (Math.Abs(diff) > 0.1f)
            {
                d.Prop.Heading = Math.Abs(diff) < 1 ? d.Target.Value : heading + diff * 0.4f;
            }
            d.LastHeading = d.SentHeading = d.Prop.Heading;

            // The other player already got through on their side. Don't let the door hold them back here.
            foreach (var o in WorldSync.Others)
            {
                if (o.Position.DistanceTo(d.Position) > 3) { continue; }
                var ped = EntityPool.GetPedByID(o.ID)?.MainPed;
                if (ped?.Exists() == true) { Function.Call(Hash.SET_ENTITY_NO_COLLISION_ENTITY, ped.Handle, d.Prop.Handle, true); }
            }
        }
    }
}
