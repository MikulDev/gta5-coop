using GTA;
using GTA.Native;
using System;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// Characters who fight on our side don't know that the other players do too: a stray bullet from one of them
    /// looks like an attack.
    /// </summary>
    internal static class Allies
    {
        private const int Interval = 250;
        private const int Like = 2; // 0 companion, 1 respect, 2 like, 3 and up neutral to hate
        private static int _last;

        public static void Tick()
        {
            var now = Environment.TickCount;
            if (now - _last < Interval) { return; }
            _last = now;

            var players = WorldSync.Others.Select(x => EntityPool.GetPedByID(x.ID)).Where(x => x?.MainPed?.Exists() == true && !x.MainPed.IsDead).ToArray();
            if (players.Length == 0) { return; }
            var mission = Game.IsMissionActive || ScriptGlobals.StoryMissionRunning;
            var ourGroup = Main.P.RelationshipGroup;
            foreach (var p in players)
            {
                // Missions may put us in another group after the other player's character was created
                if (p.MainPed.RelationshipGroup != ourGroup) { p.MainPed.RelationshipGroup = ourGroup; }
                if (p.HurtsFriends == !mission) { continue; }
                p.HurtsFriends = !mission;
                Function.Call(Hash.SET_CAN_ATTACK_FRIENDLY, p.MainPed.Handle, !mission, false);
            }
            if (!mission) { return; }

            SyncedPed[] all;
            lock (EntityPool.PedsLock) { all = EntityPool.PedsByID.Values.ToArray(); } // Also changed by the network thread
            foreach (var c in all)
            {
                if (!c.IsLocal || !c.Scripted || c.IsPlayer) { continue; }
                var ped = c.MainPed;
                // Drivers would stop driving
                if (ped?.Exists() != true || ped.IsDead || ped.IsInVehicle() || !IsAlly(ped, ourGroup)) { continue; }
                if (!players.Any(x => InCombat(ped, x.MainPed)) || InCombat(ped, Main.P)) { continue; }
                CrashTrail.Note($"Ally {c.ID} turned on another player, sent back to fight enemies");
                Function.Call(Hash.TASK_COMBAT_HATED_TARGETS_AROUND_PED, ped.Handle, 100f, 0);
            }
        }

        private static bool IsAlly(Ped ped, RelationshipGroup ourGroup)
        {
            if (ped.RelationshipGroup == ourGroup) { return true; }
            var r = Function.Call<int>(Hash.GET_RELATIONSHIP_BETWEEN_PEDS, ped.Handle, Main.P.Handle);
            return r >= 0 && r <= Like;
        }

        private static bool InCombat(Ped ped, Ped target) => Function.Call<bool>(Hash.IS_PED_IN_COMBAT, ped.Handle, target.Handle);
    }
}
