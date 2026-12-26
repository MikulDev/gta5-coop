using GTA;
using GTA.Math;
using GTA.Native;
using RageCoop.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// Keeps the players in one world instead of several overlapping ones: decides who spawns ambient
    /// population, keeps entities alive for other players and hands them over when their owner leaves.
    /// </summary>
    internal static class WorldSync
    {
        /// <summary>Hard cap on entities created for other players; GTA's pools hold 256 peds and 300 vehicles.</summary>
        public const int MaxPeds = 170;
        public const int MaxVehicles = 170;

        /// <summary>True while a higher ranked player nearby is spawning the ambient population for us.</summary>
        public static bool Deferring { get; private set; }

        /// <summary>The other players as of this frame.</summary>
        public static List<PlayerView> Others { get; private set; } = new List<PlayerView>();
        public static PlayerView Me { get; private set; }

        public static int AmbientPeds;
        public static int AmbientVehicles;

        private static readonly ConcurrentDictionary<int, int> _tombstones = new ConcurrentDictionary<int, int>();
        private const int TombstoneMs = 15000;

        public static void BeginFrame()
        {
            var others = new List<PlayerView>();
            var meIsHost = false;
            lock (EntityPool.PedsLock)
            {
                foreach (var p in PlayerList.Players.Values.ToArray())
                {
                    if (p.ID == Main.LocalPlayerID) { meIsHost = p.IsHost; continue; }
                    var ped = EntityPool.GetPedByID(p.ID);
                    var pos = ped != null && ped.LastFullSynced > 0 ? ped.Position : p.Position;
                    if (pos == default(Vector3)) { continue; } // Not in the world yet
                    var body = ped?.MainPed?.Exists() == true ? ped.MainPed : null;
                    others.Add(new PlayerView(p.ID, p.IsHost, pos, body == null ? default : ((Entity)body.CurrentVehicle ?? body).ForwardVector));
                }
            }
            Others = others;
            Me = new PlayerView(Main.LocalPlayerID, meIsHost, Main.PlayerPosition);

            var defer = SyncRules.ShouldDefer(Me, others, Deferring);
            if (defer != Deferring)
            {
                Deferring = defer;
                Main.Logger.Debug(defer ? "Another player spawns the traffic here now" : "Spawning our own traffic again");
            }

            if (Main.Ticked % 15 == 0) { MaintainAmbient(); }
            if (Main.Ticked % 600 == 0)
            {
                foreach (var t in _tombstones)
                {
                    if (Environment.TickCount - t.Value > TombstoneMs) { _tombstones.TryRemove(t.Key, out _); }
                }
            }
        }

        public static void Reset()
        {
            Deferring = false;
            Others = new List<PlayerView>();
            _tombstones.Clear();
        }

        /// <summary>Whether the entity was removed recently. Late packets must not bring it back.</summary>
        public static bool IsBuried(int id) => _tombstones.ContainsKey(id);
        public static void Bury(int id) => _tombstones[id] = Environment.TickCount;

        public static bool OwnerOutranksMe(SyncedEntity e)
        {
            return SyncRules.Outranks(e.OwnerID, e.Owner?.IsHost == true, Me.ID, Me.IsHost);
        }

        /// <summary>Whether another player is at the wheel in their own game.</summary>
        public static bool IsDrivenByOther(int vehicleID)
        {
            lock (EntityPool.PedsLock)
            {
                return EntityPool.PedsByID.Values.Any(x => x.IsPlayer && !x.IsLocal && x.Speed == 4 && x.VehicleID == vehicleID && x.Seat == VehicleSeat.Driver);
            }
        }

        #region AMBIENT ENTITIES

        /// <summary>
        /// GTA deletes ambient entities based on the local player only, so traffic would vanish around
        /// everybody else. Hold on to what is near other players, or give it to them when it's far from us.
        /// </summary>
        private static void MaintainAmbient()
        {
            lock (EntityPool.PedsLock)
            {
                foreach (var p in EntityPool.PedsByID.Values.ToArray())
                {
                    if (!p.IsLocal || p.IsPlayer || p.Scripted || p.MainPed?.Exists() != true) { continue; }
                    // Missions also pick up people and cars that were there already. From then on they belong to it.
                    if (!p.Held && p.MainPed.PopulationType == EntityPopulationType.Mission) { p.Scripted = true; continue; }
                    var pos = p.MainPed.ReadPosition();
                    var target = Nearest(pos, out var dist);
                    if (!p.MainPed.IsDead && !p.MainPed.IsInVehicle() && p.MainPed.VehicleTryingToEnter == null
                        && SyncRules.ShouldHandOver(pos.DistanceTo(Main.PlayerPosition), dist))
                    {
                        HandOver(p, target);
                        continue;
                    }
                    SetHeld(p, p.MainPed, SyncRules.ShouldHold(dist, p.Held));
                }
            }
            lock (EntityPool.VehiclesLock)
            {
                foreach (var v in EntityPool.VehiclesByID.Values.ToArray())
                {
                    if (!v.IsLocal || v.Scripted || v.MainVehicle?.Exists() != true) { continue; }
                    if (!v.Held && v.MainVehicle.PopulationType == EntityPopulationType.Mission) { v.Scripted = true; continue; }
                    if (v.MainVehicle == Main.P.CurrentVehicle || v.MainVehicle == Game.Player.LastVehicle) { continue; }
                    var pos = v.MainVehicle.ReadPosition();
                    var target = Nearest(pos, out var dist);
                    if (!v.MainVehicle.IsDead && SyncRules.ShouldHandOver(pos.DistanceTo(Main.PlayerPosition), dist))
                    {
                        var occupants = v.MainVehicle.Occupants.Select(x => x.GetSyncEntity()).ToArray();
                        if (occupants.All(x => x.IsLocal && !x.IsPlayer && !x.Scripted))
                        {
                            // Vehicle first, so the driver finds it already owned by the new player
                            HandOver(v, target);
                            foreach (var o in occupants) { HandOver(o, target); }
                            continue;
                        }
                    }
                    SetHeld(v, v.MainVehicle, SyncRules.ShouldHold(dist, v.Held));
                }
            }
        }

        private static int Nearest(Vector3 pos, out float distance)
        {
            distance = float.MaxValue;
            var id = 0;
            foreach (var o in Others)
            {
                var d = o.Position.DistanceTo(pos);
                if (d < distance) { distance = d; id = o.ID; }
            }
            return id;
        }

        private static void SetHeld(SyncedEntity e, Entity entity, bool hold)
        {
            if (e.Held == hold) { return; }
            e.Held = hold;
            if (hold) { Function.Call(Hash.SET_ENTITY_AS_MISSION_ENTITY, entity.Handle, true, true); }
            else { entity.MarkAsNoLongerNeeded(); }
        }

        private static void HandOver(SyncedEntity e, int newOwner)
        {
            SetHeld(e, (e as SyncedPed)?.MainPed ?? (Entity)((SyncedVehicle)e).MainVehicle, true);
            BecomeRemote(e, newOwner);
            SyncEvents.TriggerChangeOwner(e.ID, newOwner);
        }

        #endregion

        #region OWNERSHIP

        /// <summary>Somebody else controls the entity from now on.</summary>
        public static void BecomeRemote(SyncedEntity e, int newOwner)
        {
            var wasLocal = e.IsLocal;
            // Our own script's entity: it still needs it, whoever controls it
            if (wasLocal && e.Scripted && !e.Held) { e.Adopted = true; }
            e.OwnerID = newOwner;
            // Until the new owner sent a full update there is nothing valid to apply. Leave the entity alone.
            e.LastFullSynced = 0;
            e.LastSynced = Main.Ticked;
            e.LastSyncedStopWatch.Restart();
            if (wasLocal && e is SyncedPed p && p.MainPed?.Exists() == true) { p.ConfigurePuppet(); }
        }

        /// <summary>We control the entity from now on.</summary>
        public static void BecomeLocal(SyncedEntity e)
        {
            if (e.IsLocal) { return; }
            e.OwnerID = Main.LocalPlayerID;
            // We created it, so it has to be released before the game may clean it up.
            if (!e.Adopted) { e.Held = true; }
            e.Adopted = false;
            e.SendFullNextFrame = true;
            if (e is SyncedVehicle v) { v.LetGo(v.MainVehicle); v.SetProtected(false); v.LastEngineHealth = v.MainVehicle.EngineHealth; }
            else if (e is SyncedPed p) { p.ReleasePuppet(); }
        }

        /// <summary>
        /// The owner is gone or deleted the entity. Keep what we still need, delete the rest.
        /// </summary>
        public static void DropRemote(SyncedEntity e, string reason)
        {
            var v = e as SyncedVehicle;
            var p = e as SyncedPed;
            var exists = v != null ? v.MainVehicle?.Exists() == true : p.MainPed?.Exists() == true;
            // Deleting what one of our own scripts still uses, e.g. in a cutscene, can crash the game
            var keep = exists && (e.Adopted || (v != null && Main.P.CurrentVehicle == v.MainVehicle));
            CrashTrail.Note($"{(keep ? "Keep" : "Remove")} {(v != null ? "vehicle" : "ped")} {e.ID}, model 0x{e.Model.Hash:X8}: {reason}");
            if (keep)
            {
                // The others buried the old ID, so continue with a new one.
                if (v != null)
                {
                    lock (EntityPool.VehiclesLock)
                    {
                        EntityPool.VehiclesByID.Remove(v.ID);
                        v.ID = EntityPool.RequestNewID();
                        BecomeLocal(v);
                        EntityPool.Add(v);
                    }
                }
                else
                {
                    lock (EntityPool.PedsLock)
                    {
                        EntityPool.PedsByID.Remove(p.ID);
                        p.ID = EntityPool.RequestNewID();
                        BecomeLocal(p);
                        EntityPool.Add(p);
                    }
                }
                return;
            }
            if (v != null) { EntityPool.RemoveVehicle(v.ID, reason); }
            else { EntityPool.RemovePed(p.ID, reason); }
        }

        #endregion
    }

    /// <summary>
    /// When two players run the same mission or shop script, both games spawn the same characters and
    /// vehicles. This pairs such twins up: one player's copy becomes the synced one, and the other
    /// player's game keeps its own entity (so its script still works) but shows the synced state on it.
    /// </summary>
    internal static class EntityMerger
    {
        internal enum Result
        {
            /// <summary>No twin here, create the entity.</summary>
            Create,
            /// <summary>A local entity now stands in for it.</summary>
            Adopted,
            /// <summary>Our twin wins; the other player should drop theirs any moment.</summary>
            Wait
        }

        private const int WaitMs = 3000;

        #region PEDS
        public static Result Resolve(SyncedPed remote)
        {
            if (!remote.Scripted || remote.IsPlayer) { return Result.Create; }
            var local = EntityPool.PedsByHandle.Values.Where(x => IsMergeableLocal(x) && AreTwins(remote, x))
                .OrderBy(x => x.MainPed.Position.DistanceTo(remote.Position)).FirstOrDefault();
            if (local == null) { return Result.Create; }
            if (!SyncRules.RemoteWins(false, false, WorldSync.OwnerOutranksMe(remote))) { return Wait(remote); }
            Adopt(remote, local);
            return Result.Adopted;
        }

        /// <summary>A script here just spawned a ped. See if somebody already synced its twin to us.</summary>
        public static void MergeNew(SyncedPed local)
        {
            if (!IsMergeableLocal(local)) { return; }
            var remote = EntityPool.PedsByID.Values.Where(x => !x.IsLocal && x.Scripted && !x.Adopted && !x.IsPlayer
                && x.LastFullSynced > 0 && AreTwins(x, local))
                .OrderBy(x => x.Position.DistanceTo(local.MainPed.Position)).FirstOrDefault();
            if (remote != null && SyncRules.RemoteWins(false, false, WorldSync.OwnerOutranksMe(remote))) { Adopt(remote, local); }
        }

        private static bool IsMergeableLocal(SyncedPed x) =>
            x.IsLocal && x.Scripted && !x.IsPlayer && x.MainPed?.Exists() == true && x.MainPed != Main.P;

        private static bool AreTwins(SyncedPed remote, SyncedPed local) =>
            remote.Model.Hash == local.MainPed.Model.Hash
            && SameSpot(remote, remote.Position, local, local.MainPed.Position, SyncRules.PedMergeDistance);

        private static void Adopt(SyncedPed remote, SyncedPed local)
        {
            var ped = local.MainPed;
            var old = remote.MainPed;
            EntityPool.Forget(local);
            if (old != null && old != ped && old.Exists())
            {
                EntityPool.PedsByHandle.Remove(old.Handle);
                old.Delete();
            }
            remote.MainPed = ped;
            remote.Adopted = true;
            // Our script may still hold its own one back for a scene the other game is past already
            ped.IsPositionFrozen = false;
            ped.IsCollisionEnabled = true;
            remote.ConfigurePuppet(keepRelationship: true);
            EntityPool.Add(remote);
            Main.Logger.Debug($"Merged ped {local.ID} into {remote.ID}");
            CrashTrail.Note($"Merged ped {local.ID} into {remote.ID}");
        }
        #endregion

        #region VEHICLES
        public static Result Resolve(SyncedVehicle remote)
        {
            if (!remote.Scripted) { return Result.Create; }
            var local = EntityPool.VehiclesByHandle.Values.Where(x => IsMergeableLocal(x) && AreTwins(remote, x))
                .OrderBy(x => x.MainVehicle.Position.DistanceTo(remote.Position)).FirstOrDefault();
            if (local == null) { return Result.Create; }
            if (!RemoteWins(remote, local)) { return Wait(remote); }
            Adopt(remote, local);
            return Result.Adopted;
        }

        public static void MergeNew(SyncedVehicle local)
        {
            if (!IsMergeableLocal(local)) { return; }
            var remote = EntityPool.VehiclesByID.Values.Where(x => !x.IsLocal && x.Scripted && !x.Adopted
                && x.LastFullSynced > 0 && AreTwins(x, local))
                .OrderBy(x => x.Position.DistanceTo(local.MainVehicle.Position)).FirstOrDefault();
            if (remote != null && RemoteWins(remote, local)) { Adopt(remote, local); }
        }

        private static bool RemoteWins(SyncedVehicle remote, SyncedVehicle local)
        {
            var remoteDriven = WorldSync.IsDrivenByOther(remote.ID);
            var localDriven = local.MainVehicle.Driver == Main.P;
            return SyncRules.RemoteWins(remoteDriven, localDriven, WorldSync.OwnerOutranksMe(remote));
        }

        private static bool IsMergeableLocal(SyncedVehicle x) =>
            x.IsLocal && x.Scripted && x.MainVehicle?.Exists() == true;

        private static bool AreTwins(SyncedVehicle remote, SyncedVehicle local) =>
            remote.Model.Hash == local.MainVehicle.Model.Hash
            && SameSpot(remote, remote.Position, local, local.MainVehicle.Position, SyncRules.VehicleMergeDistance);

        private static void Adopt(SyncedVehicle remote, SyncedVehicle local)
        {
            var veh = local.MainVehicle;
            var old = remote.MainVehicle;
            EntityPool.Forget(local);
            if (old != null && old != veh && old.Exists())
            {
                EntityPool.VehiclesByHandle.Remove(old.Handle);
                old.Delete();
            }
            remote.MainVehicle = veh;
            veh.IsPositionFrozen = false;
            veh.IsCollisionEnabled = true;
            veh.IsVisible = true;
            remote.ForgetProtection();
            remote.Adopted = true;
            remote.SetUpFixedData();
            EntityPool.Add(remote);
            Main.Logger.Debug($"Merged vehicle {local.ID} into {remote.ID}");
            CrashTrail.Note($"Merged vehicle {local.ID} into {remote.ID}");
        }
        #endregion

        /// <summary>
        /// The two games run seconds apart, so one twin may have walked off already. Compare where they
        /// are and where they were first seen.
        /// </summary>
        private static bool SameSpot(SyncedEntity a, Vector3 aNow, SyncedEntity b, Vector3 bNow, float range)
        {
            return aNow.DistanceTo(bNow) < range || a.FirstPosition.DistanceTo(b.FirstPosition) < range
                || a.FirstPosition.DistanceTo(bNow) < range || aNow.DistanceTo(b.FirstPosition) < range;
        }

        private static Result Wait(SyncedEntity remote)
        {
            if (remote.WaitingSince == null) { remote.WaitingSince = Environment.TickCount; }
            // Still there? Then it's no twin, just another one of the same model.
            return Environment.TickCount - remote.WaitingSince.Value > WaitMs ? Result.Create : Result.Wait;
        }
    }
}
