using GTA;
using GTA.Native;
using Lidgren.Network;
using RageCoop.Client.Scripting;
using RageCoop.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace RageCoop.Client
{
    internal class EntityPool
    {
        public static object PedsLock = new object();
#if BENCHMARK
        private static Stopwatch PerfCounter=new Stopwatch();
        private static Stopwatch PerfCounter2=Stopwatch.StartNew();
#endif
        #region ACTIVE INSTANCES

        public static Dictionary<int, SyncedPed> PedsByID = new Dictionary<int, SyncedPed>();
        public static Dictionary<int, SyncedPed> PedsByHandle = new Dictionary<int, SyncedPed>();


        public static Dictionary<int, SyncedVehicle> VehiclesByID = new Dictionary<int, SyncedVehicle>();
        public static Dictionary<int, SyncedVehicle> VehiclesByHandle = new Dictionary<int, SyncedVehicle>();

        public static Dictionary<int, SyncedProjectile> ProjectilesByID = new Dictionary<int, SyncedProjectile>();
        public static Dictionary<int, SyncedProjectile> ProjectilesByHandle = new Dictionary<int, SyncedProjectile>();

        public static Dictionary<int, SyncedProp> ServerProps = new Dictionary<int, SyncedProp>();
        public static Dictionary<int, Blip> ServerBlips = new Dictionary<int, Blip>();

        #endregion

        #region LOCKS

        public static object VehiclesLock = new object();
        public static object ProjectilesLock = new object();
        public static object PropsLock = new object();
        public static object BlipsLock = new object();

        #endregion
        public static void Cleanup(bool keepPlayer = true, bool keepMine = true)
        {
            Riding.Stop();
            // Let the game clean up traffic again that we kept for the others
            foreach (var p in PedsByID.Values.Where(x => x.IsLocal && x.Held && x.MainPed?.Exists() == true)) { p.Held = false; p.MainPed.MarkAsNoLongerNeeded(); }
            foreach (var v in VehiclesByID.Values.Where(x => x.IsLocal && x.Held && x.MainVehicle?.Exists() == true)) { v.Held = false; v.MainVehicle.MarkAsNoLongerNeeded(); }

            // Entities our own scripts still need stay in the game
            foreach (var p in PedsByID.Values.Where(x => x.Adopted && x.MainPed != null).ToArray())
            {
                p.ReleasePuppet();
                PedsByID.Remove(p.ID);
            }
            foreach (var v in VehiclesByID.Values.Where(x => x.Adopted || (x.MainVehicle != null && x.MainVehicle == Game.Player.Character.CurrentVehicle)).ToArray())
            {
                v.SetProtected(false);
                VehiclesByID.Remove(v.ID);
            }
            WorldSync.Reset();
            _worldKnown = false;
            DoorSync.Reset();
            StorySync.Reset();
            foreach (var ped in PedsByID.Values.ToArray())
            {
                if ((keepPlayer && (ped.ID == Main.LocalPlayerID)) || (keepMine && (ped.OwnerID == Main.LocalPlayerID))) { continue; }
                RemovePed(ped.ID);
            }
            PedsByID.Clear();
            PedsByHandle.Clear();

            foreach (int id in VehiclesByID.Keys.ToArray())
            {
                if (keepMine && (VehiclesByID[id].OwnerID == Main.LocalPlayerID)) { continue; }
                RemoveVehicle(id);
            }
            VehiclesByID.Clear();
            VehiclesByHandle.Clear();

            foreach (var p in ProjectilesByID.Values)
            {
                if (p.Shooter.ID != Main.LocalPlayerID && p.MainProjectile != null && p.MainProjectile.Exists())
                {
                    p.MainProjectile.Delete();
                }
            }
            ProjectilesByID.Clear();
            ProjectilesByHandle.Clear();

            foreach (var p in ServerProps.Values)
            {
                p?.MainProp?.Delete();
            }
            ServerProps.Clear();

            foreach (var b in ServerBlips.Values)
            {
                if (b.Exists())
                {
                    b.Delete();
                }
            }
            ServerBlips.Clear();
        }

        #region PEDS
        public static SyncedPed GetPedByID(int id) => PedsByID.TryGetValue(id, out var p) ? p : null;
        public static SyncedPed GetPedByHandle(int handle) => PedsByHandle.TryGetValue(handle, out var p) ? p : null;
        public static List<int> GetPedIDs() => new List<int>(PedsByID.Keys);
        public static bool AddPlayer()
        {
            Ped p = Game.Player.Character;
            // var clipset=p.Gender==Gender.Male? "MOVE_M@TOUGH_GUY@" : "MOVE_F@TOUGH_GUY@";
            // Function.Call(Hash.SET_PED_MOVEMENT_CLIPSET,p,clipset,1f);
            SyncedPed player = GetPedByID(Main.LocalPlayerID);
            if (player == null)
            {
                Main.Logger.Debug($"Creating SyncEntity for player, handle:{p.Handle}");
                SyncedPed c = new SyncedPed(p);
                // If LocalPlayerID was pre-assigned during handshake, reuse it so our ped ID
                // matches what the server already registered us under.
                if (Main.LocalPlayerID != 0)
                    c.ID = Main.LocalPlayerID;
                Main.LocalPlayerID = c.OwnerID = c.ID;
                Add(c);
                Main.Logger.Debug($"Local player ID is:{c.ID}");
                PlayerList.SetPlayer(c.ID, Main.Settings.Username);
                return true;
            }

            if (player.MainPed != p)
            {
                // Player model or character changed
                foreach (var key in PedsByHandle.Where(x => x.Value == player).Select(x => x.Key).ToArray())
                {
                    PedsByHandle.Remove(key);
                }
                // The character we switched to may have been synced as an NPC. It's the player now, don't delete it.
                if (PedsByHandle.TryGetValue(p.Handle, out var npc)) { Forget(npc); }
                player.MainPed = p;
                player.SendFullNextFrame = true;
                PedsByHandle[p.Handle] = player;
            }
            return false;
        }
        public static void Add(SyncedPed c)
        {
            if (PedsByID.ContainsKey(c.ID))
            {
                PedsByID[c.ID] = c;
            }
            else
            {
                PedsByID.Add(c.ID, c);
            }
            if (c.MainPed == null) { return; }
            if (PedsByHandle.ContainsKey(c.MainPed.Handle))
            {
                PedsByHandle[c.MainPed.Handle] = c;
            }
            else
            {
                PedsByHandle.Add(c.MainPed.Handle, c);
            }
            if (c.IsLocal)
            {
                API.Events.InvokePedSpawned(c);
            }
        }
        public static void RemovePed(int id, string reason = "Cleanup")
        {
            if (PedsByID.ContainsKey(id))
            {
                SyncedPed c = PedsByID[id];
                var p = c.MainPed;
                if (p != null)
                {
                    if (PedsByHandle.ContainsKey(p.Handle))
                    {
                        PedsByHandle.Remove(p.Handle);
                    }
                    // Main.Logger.Debug($"Removing ped {c.ID}. Reason:{reason}");
                    p.AttachedBlip?.Delete();
                    p.Kill();
                    p.Model.MarkAsNoLongerNeeded();
                    p.MarkAsNoLongerNeeded();
                    p.Delete();
                }
                c.PedBlip?.Delete();
                c.ParachuteProp?.Delete();
                PedsByID.Remove(id);
                if (c.IsLocal)
                {
                    API.Events.InvokePedDeleted(c);
                }
            }
        }
        #endregion

        #region VEHICLES
        public static SyncedVehicle GetVehicleByID(int id) => VehiclesByID.TryGetValue(id, out var v) ? v : null;
        public static SyncedVehicle GetVehicleByHandle(int handle) => VehiclesByHandle.TryGetValue(handle, out var v) ? v : null;
        public static List<int> GetVehicleIDs() => new List<int>(VehiclesByID.Keys);
        public static void Add(SyncedVehicle v)
        {
            if (VehiclesByID.ContainsKey(v.ID))
            {
                VehiclesByID[v.ID] = v;
            }
            else
            {
                VehiclesByID.Add(v.ID, v);
            }
            if (v.MainVehicle == null) { return; }
            if (VehiclesByHandle.ContainsKey(v.MainVehicle.Handle))
            {
                VehiclesByHandle[v.MainVehicle.Handle] = v;
            }
            else
            {
                VehiclesByHandle.Add(v.MainVehicle.Handle, v);
            }
            if (v.IsLocal)
            {
                API.Events.InvokeVehicleSpawned(v);
            }
        }
        public static void RemoveVehicle(int id, string reason = "Cleanup")
        {
            if (VehiclesByID.ContainsKey(id))
            {
                SyncedVehicle v = VehiclesByID[id];
                var veh = v.MainVehicle;
                if (veh != null)
                {
                    if (Riding.IsOn(veh)) { Riding.Stop(); }
                    if (VehiclesByHandle.ContainsKey(veh.Handle))
                    {
                        VehiclesByHandle.Remove(veh.Handle);
                    }
                    // Main.Logger.Debug($"Removing vehicle {v.ID}. Reason:{reason}");
                    veh.AttachedBlip?.Delete();
                    veh.Model.MarkAsNoLongerNeeded();
                    veh.MarkAsNoLongerNeeded();
                    veh.Delete();
                }
                VehiclesByID.Remove(id);
                if (v.IsLocal) { API.Events.InvokeVehicleDeleted(v); }
            }
        }

        #endregion

        #region PROJECTILES
        public static SyncedProjectile GetProjectileByID(int id)
        {
            return ProjectilesByID.TryGetValue(id, out var p) ? p : null;
        }
        public static void Add(SyncedProjectile p)
        {
            if (!p.IsValid) { return; }
            if (p.WeaponHash == (WeaponHash)VehicleWeaponHash.Tank)
            {
                Networking.SendBullet(p.Position, p.Position + p.Velocity, (uint)VehicleWeaponHash.Tank, ((SyncedVehicle)p.Shooter).MainVehicle.Driver.GetSyncEntity().ID);
            }
            if (ProjectilesByID.ContainsKey(p.ID))
            {
                ProjectilesByID[p.ID] = p;
            }
            else
            {
                ProjectilesByID.Add(p.ID, p);
            }
            if (p.MainProjectile == null) { return; }
            if (ProjectilesByHandle.ContainsKey(p.MainProjectile.Handle))
            {
                ProjectilesByHandle[p.MainProjectile.Handle] = p;
            }
            else
            {
                ProjectilesByHandle.Add(p.MainProjectile.Handle, p);
            }
        }
        public static void RemoveProjectile(int id, string reason)
        {
            if (ProjectilesByID.ContainsKey(id))
            {
                SyncedProjectile sp = ProjectilesByID[id];
                var p = sp.MainProjectile;
                if (p != null)
                {
                    if (ProjectilesByHandle.ContainsKey(p.Handle))
                    {
                        ProjectilesByHandle.Remove(p.Handle);
                    }
                    //Main.Logger.Debug($"Removing projectile {sp.ID}. Reason:{reason}");
                    if (sp.Exploded) p.Explode();
                }
                ProjectilesByID.Remove(id);
            }
        }

        public static bool PedExists(int id) => PedsByID.ContainsKey(id);
        public static bool VehicleExists(int id) => VehiclesByID.ContainsKey(id);
        public static bool ProjectileExists(int id) => ProjectilesByID.ContainsKey(id);
        #endregion
        private static int vehStateIndex;
        private static int pedStateIndex;
        private static int vehStatesPerFrame;
        private static int pedStatesPerFrame;
        private static int i;
        private static readonly HashSet<PedHash> _mainCharacters = new HashSet<PedHash> { PedHash.Michael, PedHash.Franklin, PedHash.Franklin02, PedHash.Trevor };
        public static Ped[] allPeds = new Ped[0];
        public static Vehicle[] allVehicles = new Vehicle[0];
        public static Projectile[] allProjectiles = new Projectile[0];

        public static void DoSync()
        {
            UpdateTargets();
            WorldSync.BeginFrame();
#if BENCHMARK
            PerfCounter.Restart();
            Debug.TimeStamps[TimeStamp.CheckProjectiles]=PerfCounter.ElapsedTicks;
#endif
            allPeds = World.GetAllPeds();
            allVehicles = World.GetAllVehicles();
            ShvdnWorkarounds.CheckProjectilePool();
            try { allProjectiles = World.GetAllProjectiles(); }
            catch (Exception) { allProjectiles = new Projectile[0]; }
            PreventPopUps();
            vehStatesPerFrame = allVehicles.Length * 2 / (int)Game.FPS + 1;
            pedStatesPerFrame = allPeds.Length * 2 / (int)Game.FPS + 1;
#if BENCHMARK

            Debug.TimeStamps[TimeStamp.GetAllEntities]=PerfCounter.ElapsedTicks;
#endif

            CrashTrail.Enter(CrashTrail.Stage.Projectiles);
            lock (ProjectilesLock)
            {

                foreach (Projectile p in allProjectiles)
                {
                    if (!ProjectilesByHandle.ContainsKey(p.Handle))
                    {
                        Add(new SyncedProjectile(p));
                    }
                }

                foreach (SyncedProjectile p in ProjectilesByID.Values.ToArray())
                {
                    // Outgoing sync
                    if (p.IsLocal)
                    {
                        if (p.MainProjectile.AttachedEntity == null)
                        {
                            // Prevent projectiles from exploding next to vehicle
                            if (p.WeaponHash == (WeaponHash)VehicleWeaponHash.Tank || (p.MainProjectile.OwnerEntity?.EntityType == EntityType.Vehicle && p.MainProjectile.Position.DistanceTo(p.Origin) < 2))
                            {
                                continue;
                            }
                            Networking.SendProjectile(p);
                        }
                    }
                    else // Incoming sync
                    {
                        if (p.Exploded || p.IsOutOfSync)
                        {
                            RemoveProjectile(p.ID, "OutOfSync | Exploded");
                        }
                        else
                        {
                            p.Update();
                        }
                    }
                }
            }

            lock (PedsLock) { SyncPeds(); }
            lock (VehiclesLock) { SyncVehicles(); }
            CrashTrail.Enter(CrashTrail.Stage.Doors);
            try { DoorSync.Tick(); }
            catch (Exception ex) { LogEntityError("doors", ex); }
            CrashTrail.Enter(CrashTrail.Stage.Story);
            try { StorySync.Tick(); }
            catch (Exception ex)
            {
                ObjectiveProxy.Reset(); // Never leave the leader behind a still camera
                LogEntityError("story", ex);
            }
            Networking.Peer.FlushSendQueue();
        }

        /// <summary>False until everything that was there when we connected is registered.</summary>
        private static bool _worldKnown;

        /// <summary>
        /// The game creates traffic where its own player can't see it, which may be right in front of another one.
        /// Take it away again before anybody gets to see it.
        /// </summary>
        private static void PreventPopUps()
        {
            if (!_worldKnown) { _worldKnown = true; return; }
            if (WorldSync.Others.Count == 0) { return; }
            var removed = false;
            foreach (var v in allVehicles)
            {
                if (VehiclesByHandle.ContainsKey(v.Handle) || !IsTraffic(v.PopulationType) || v == Main.P.CurrentVehicle || v == Main.P.VehicleTryingToEnter
                    || !SyncRules.WouldPopUp(v.Position, WorldSync.Others, SyncRules.PopUpVehicleDistance)) { continue; }
                var occupants = v.Occupants;
                if (occupants.Any(x => PedsByHandle.ContainsKey(x.Handle) || !IsTraffic(x.PopulationType))) { continue; }
                foreach (var p in occupants) { p.Delete(); }
                v.Delete();
                removed = true;
            }
            foreach (var p in allPeds)
            {
                if (PedsByHandle.ContainsKey(p.Handle) || !p.Exists() || p.PopulationType != EntityPopulationType.RandomAmbient || p.IsInVehicle()
                    || !SyncRules.WouldPopUp(p.Position, WorldSync.Others, SyncRules.PopUpPedDistance)) { continue; }
                p.Delete();
                removed = true;
            }
            if (!removed) { return; }
            allPeds = allPeds.Where(x => x.Exists()).ToArray();
            allVehicles = allVehicles.Where(x => x.Exists()).ToArray();
        }
        private static bool IsTraffic(EntityPopulationType t) => t == EntityPopulationType.RandomAmbient || t == EntityPopulationType.RandomParked;

        private static void SyncPeds()
        {
            AddPlayer();
            var limit = Main.Settings.WorldPedSoftLimit;
            var ambient = PedsByID.Values.Count(x => x.IsLocal && !x.Scripted && !x.IsPlayer);
            // While switching characters the game moves the player between peds. Wait until it's done.
            var switching = Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS);

            foreach (Ped p in allPeds)
            {
                if (PedsByHandle.ContainsKey(p.Handle) || p == Game.Player.Character) { continue; }
                if (switching && _mainCharacters.Contains((PedHash)p.Model.Hash)) { continue; }

                var type = p.PopulationType;
                // Density is reduced near the limit (see WorldThread). This only catches what slips through.
                if (limit >= 0 && ambient > limit + 10 && type == EntityPopulationType.RandomAmbient && !p.IsInVehicle() && !p.IsOnScreen)
                {
                    p.Delete();
                    continue;
                }
                var c = new SyncedPed(p);
                Add(c);
                if (c.Scripted) { EntityMerger.MergeNew(c); }
                else { ambient++; }
            }
            WorldSync.AmbientPeds = ambient;

            var ps = PedsByID.Values.ToArray();
            pedStateIndex += pedStatesPerFrame;
            if (pedStateIndex >= ps.Length) { pedStateIndex = 0; }

            i = -1;
            foreach (SyncedPed c in ps)
            {
                i++;
                // Removed or merged while handling an earlier one
                if (GetPedByID(c.ID) != c) { continue; }
                CrashTrail.Enter(CrashTrail.Stage.Ped, c.ID, c.Model.Hash);
                try
                {
                    if ((c.MainPed != null) && (!c.MainPed.Exists()))
                    {
                        if (c.IsLocal) { RemovePed(c.ID, "non-existent"); continue; }
                        // Another player's entity vanished here only. Create it again.
                        PedsByHandle.Remove(c.MainPed.Handle);
                        c.MainPed = null;
                        c.Adopted = false;
                    }

                    if (c.IsLocal) // Outgoing sync
                    {
                        if (c.IsPlayer && ObjectiveProxy.Away) { continue; } // Others needn't see the detour
                        // event check
                        SyncEvents.Check(c);
                        Networking.SendPed(c, (i - pedStateIndex) >= 0 && (i - pedStateIndex) < pedStatesPerFrame);
                    }
                    else // Incoming sync
                    {
                        c.Update();
                        if (c.IsOutOfSync) { WorldSync.DropRemote(c, "OutOfSync"); }
                    }
                }
                catch (Exception ex) { LogEntityError("ped", ex); }
            }
        }

        private static void SyncVehicles()
        {
            var limit = Main.Settings.WorldVehicleSoftLimit;
            var ambient = VehiclesByID.Values.Count(x => x.IsLocal && !x.Scripted);

            foreach (Vehicle veh in allVehicles)
            {
                if (VehiclesByHandle.ContainsKey(veh.Handle)) { continue; }
                var type = veh.PopulationType;
                if (limit >= 0 && ambient > limit + 10 && !veh.IsOnScreen && veh != Main.P.CurrentVehicle
                    && (type == EntityPopulationType.RandomAmbient || type == EntityPopulationType.RandomParked)
                    && !veh.Occupants.Any(x => PedsByHandle.TryGetValue(x.Handle, out var o) && (!o.IsLocal || o.IsPlayer)))
                {
                    foreach (var p in veh.Occupants)
                    {
                        var c = GetPedByHandle(p.Handle);
                        if (c != null) { RemovePed(c.ID, "ThrottleTraffic"); }
                        else { p.Delete(); }
                    }
                    veh.Delete();
                    continue;
                }
                var v = new SyncedVehicle(veh);
                Add(v);
                if (v.Scripted) { EntityMerger.MergeNew(v); }
                else { ambient++; }
            }
            WorldSync.AmbientVehicles = ambient;

            var check = Main.Ticked % 100 == 0;
            var vs = VehiclesByID.Values.ToArray();
            vehStateIndex += vehStatesPerFrame;
            if (vehStateIndex >= vs.Length) { vehStateIndex = 0; }

            i = -1;
            foreach (SyncedVehicle v in vs)
            {
                i++;
                if (GetVehicleByID(v.ID) != v) { continue; }
                CrashTrail.Enter(CrashTrail.Stage.Vehicle, v.ID, v.Model.Hash);
                try
                {
                    if ((v.MainVehicle != null) && (!v.MainVehicle.Exists()))
                    {
                        if (v.IsLocal) { RemoveVehicle(v.ID, "non-existent"); continue; }
                        VehiclesByHandle.Remove(v.MainVehicle.Handle);
                        v.MainVehicle = null;
                        v.Adopted = false;
                    }
                    if (check) { v.SetUpFixedData(); }

                    if (v.IsLocal) // Outgoing sync
                    {
                        if (!v.MainVehicle.IsVisible) { continue; }
                        SyncEvents.Check(v);
                        Networking.SendVehicle(v, (i - vehStateIndex) >= 0 && (i - vehStateIndex) < vehStatesPerFrame);
                    }
                    else // Incoming sync
                    {
                        v.Update();
                        if (v.IsOutOfSync) { WorldSync.DropRemote(v, "OutOfSync"); }
                    }
                }
                catch (Exception ex) { LogEntityError("vehicle", ex); }
            }
        }

        /// <summary>One bad entity must not stop the ones after it from syncing.</summary>
        private static void LogEntityError(string what, Exception ex)
        {
            ShvdnWorkarounds.LogOnce($"sync:{what}:{ex.GetType().Name}:{ex.TargetSite?.Name}", $"Syncing {what} threw: {ex}");
        }

        /// <summary>
        /// Stop syncing a local entity without deleting it from the game, and tell the others.
        /// </summary>
        public static void Forget(SyncedPed c)
        {
            lock (PedsLock)
            {
                PedsByID.Remove(c.ID);
                if (c.MainPed != null) { PedsByHandle.Remove(c.MainPed.Handle); }
            }
            API.Events.InvokePedDeleted(c);
        }
        public static void Forget(SyncedVehicle v)
        {
            lock (VehiclesLock)
            {
                VehiclesByID.Remove(v.ID);
                if (v.MainVehicle != null) { VehiclesByHandle.Remove(v.MainVehicle.Handle); }
            }
            API.Events.InvokeVehicleDeleted(v);
        }

        private static void UpdateTargets()
        {
            Networking.Targets = new List<NetConnection>(PlayerList.Players.Count) { Networking.ServerConnection };
            foreach (var p in PlayerList.Players.Values.ToArray())
            {
                if (p.HasDirectConnection && p.Position.DistanceTo(Main.PlayerPosition) < 500)
                {
                    Networking.Targets.Add(p.Connection);
                }
            }
        }

        public static void RemoveAllFromPlayer(int playerPedId)
        {
            foreach (SyncedPed p in PedsByID.Values.ToArray())
            {
                if (p.OwnerID == playerPedId)
                {
                    WorldSync.DropRemote(p, "Owner left");
                }
            }

            foreach (SyncedVehicle v in VehiclesByID.Values.ToArray())
            {
                if (v.OwnerID == playerPedId)
                {
                    WorldSync.DropRemote(v, "Owner left");
                }
            }
        }

        public static int RequestNewID()
        {
            int ID = 0;
            while ((ID == 0) || PedsByID.ContainsKey(ID) || VehiclesByID.ContainsKey(ID) || ProjectilesByID.ContainsKey(ID))
            {
                byte[] rngBytes = new byte[4];

                RandomNumberGenerator.Create().GetBytes(rngBytes);

                // Convert the bytes into an integer
                ID = BitConverter.ToInt32(rngBytes, 0);
            }
            return ID;
        }
        private static void SetBudget(int b)
        {
            Function.Call(Hash.SET_PED_POPULATION_BUDGET, b); // 0 - 3
            Function.Call(Hash.SET_VEHICLE_POPULATION_BUDGET, b); // 0 - 3
        }
        public static string DumpDebug()
        {
            return $"\nID_Peds: {PedsByID.Count}" +
                   $"\nHandle_Peds: {PedsByHandle.Count}" +
                   $"\nID_Vehicles: {VehiclesByID.Count}" +
                   $"\nHandle_vehicles: {VehiclesByHandle.Count}" +
                   $"\nID_Projectiles: {ProjectilesByID.Count}" +
                   $"\nHandle_Projectiles: {ProjectilesByHandle.Count}" +
                   $"\npedStatesPerFrame: {pedStatesPerFrame}" +
                   $"\nvehStatesPerFrame: {vehStatesPerFrame}";
        }
        public static class ThreadSafe
        {
            public static void Add(SyncedVehicle v)
            {
                lock (VehiclesLock)
                {
                    EntityPool.Add(v);
                }
            }
            public static void Add(SyncedPed p)
            {
                lock (PedsLock)
                {
                    EntityPool.Add(p);
                }
            }
            public static void Add(SyncedProjectile sp)
            {
                lock (ProjectilesLock)
                {
                    EntityPool.Add(sp);
                }
            }
        }
    }
}
