using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>Turns a follower into the leader's character on the spot, without the game's camera flight.</summary>
    internal static class CharacterMatcher
    {
        private const int RecognizeMs = 3000;

        private static int _original;
        private static int _changedAt;
        private static bool _changing;

        /// <summary>The game hasn't registered the new character yet.</summary>
        public static bool Busy
        {
            get
            {
                if (_changing && (Environment.TickCount - _changedAt > RecognizeMs || (Environment.TickCount - _changedAt > 500 && ScriptGlobals.CharacterRecognized))) { _changing = false; }
                return _changing;
            }
        }

        public static void Match(int model)
        {
            if (Main.P.Model.Hash == model || Busy || !SafeNow) { return; }
            var wanted = new Model(model);
            if (!wanted.IsLoaded) { wanted.Request(); return; }
            ScriptGlobals.ReleaseSlot();
            if (_original == 0) { _original = Main.P.Model.Hash; }
            Change(wanted);
        }

        public static void Restore()
        {
            if (_original == 0) { return; }
            var model = new Model(_original);
            _original = 0;
            if (Main.P?.Exists() != true || Main.P.IsDead || Main.P.Model == model) { return; }
            if (model.Request(1000)) { Change(model); }
        }

        private static bool SafeNow
        {
            get
            {
                var p = Main.P;
                return !p.IsDead && !p.IsRagdoll && !p.IsFalling && !p.IsInAir && !p.IsClimbing && !p.IsGettingIntoVehicle && Game.Player.CanControlCharacter
                    && !StorySync.IsSwitching && !Game.IsCutsceneActive && !Screen.IsFadedOut && !Screen.IsFadingOut;
            }
        }

        private static void Change(Model model)
        {
            var old = Main.P;
            var weapons = new List<Tuple<WeaponHash, int, WeaponTint, List<WeaponComponentHash>>>();
            foreach (var hash in Enum.GetValues(typeof(WeaponHash)).Cast<WeaponHash>().Distinct())
            {
                if (hash == WeaponHash.Unarmed || !old.Weapons.HasWeapon(hash)) { continue; }
                var w = old.Weapons[hash];
                var parts = new List<WeaponComponentHash>();
                foreach (WeaponComponent c in w.Components) { if (c.Active) { parts.Add(c.ComponentHash); } }
                weapons.Add(Tuple.Create(hash, w.Ammo, w.Tint, parts));
            }
            var current = old.Weapons.Current?.Hash ?? WeaponHash.Unarmed;
            var health = (float)old.Health / Math.Max(1, old.MaxHealth);
            var armor = old.Armor;
            var vehicle = old.CurrentVehicle;
            var seat = old.SeatIndex;
            var heading = old.Heading;

            if (!Game.Player.ChangeModel(model)) { Main.Logger.Warning("Story: changing the character failed"); return; }
            _changing = true;
            _changedAt = Environment.TickCount;

            var ped = Main.P = Game.Player.Character;
            Function.Call(Hash.SET_PED_DEFAULT_COMPONENT_VARIATION, ped.Handle);
            ped.Heading = heading;
            if (vehicle?.Exists() == true) { ped.SetIntoVehicle(vehicle, seat); }
            foreach (var w in weapons)
            {
                var given = ped.Weapons.Give(w.Item1, 0, false, true);
                foreach (var part in w.Item4) { Function.Call(Hash.GIVE_WEAPON_COMPONENT_TO_PED, ped.Handle, (uint)w.Item1, (uint)part); }
                Function.Call(Hash.SET_PED_AMMO, ped.Handle, (uint)w.Item1, w.Item2, false);
                if (given != null) { given.Tint = w.Item3; }
            }
            if (ped.Weapons.HasWeapon(current)) { ped.Weapons.Select(current); }
            ped.Health = Math.Max(101, (int)(health * ped.MaxHealth));
            ped.Armor = armor;
            model.MarkAsNoLongerNeeded();
            Main.Logger.Debug($"Story: now playing as {(PedHash)model.Hash}");
        }
    }

    /// <summary>Moves the player far away without dropping them through a world that isn't loaded.</summary>
    internal static class Teleport
    {
        /// <summary>Longest wait for the other player's vehicle to show up here, including the loading.</summary>
        private const int VehicleMs = 12000;
        public static bool Busy { get; private set; }

        /// <summary>Go to another player, into their vehicle if they're in one.</summary>
        public static void To(SyncedPed target)
        {
            if (Busy) { return; }
            Busy = true;
            var id = target.ID;
            var position = target.Position;
            var started = Environment.TickCount;
            var moved = false;
            Screen.FadeOut(300);
            Main.QueueAction(() =>
            {
                var ped = Game.Player.Character;
                try
                {
                    var waited = Environment.TickCount - started;
                    if (!moved)
                    {
                        if (!Screen.IsFadedOut && waited < 1000) { return false; }
                        if (!Game.Player.CanControlCharacter || ped.IsDead) { Finish(ped); return true; }
                        moved = true;
                        Riding.Stop();
                        Function.Call(Hash.CLEAR_PED_TASKS_IMMEDIATELY, ped.Handle);
                        ped.IsPositionFrozen = true;
                        ped.IsCollisionEnabled = false; // They may be driving right through this place
                    }
                    // They keep moving while the world loads around us
                    var other = EntityPool.GetPedByID(id);
                    if (other != null) { position = other.Position; }
                    ped.PositionNoOffset = position + new Vector3(0, 0, 1);
                    Function.Call(Hash.REQUEST_COLLISION_AT_COORD, position.X, position.Y, position.Z);
                    if (!Function.Call<bool>(Hash.HAS_COLLISION_LOADED_AROUND_ENTITY, ped.Handle) && waited < 10000) { return false; }

                    if (other?.Speed == 4) // Sitting in a vehicle
                    {
                        var vehicle = other.CurrentVehicle?.MainVehicle;
                        if (vehicle?.Exists() == true && !vehicle.IsDead)
                        {
                            Finish(ped);
                            var seat = Riding.FreeSeat(vehicle);
                            if (seat != RageCoop.Core.SyncRules.NoSeat) { ped.SetIntoVehicle(vehicle, (VehicleSeat)seat); }
                            else { Riding.Share(vehicle); }
                            return true;
                        }
                        if (waited < VehicleMs) { return false; }
                    }
                    var safe = World.GetSafeCoordForPed(position, false, 16);
                    // Not found, or on another floor
                    if (safe == default(Vector3) || safe.DistanceTo(position) > 15) { safe = position + new Vector3(1, 1, 0); }
                    ped.Position = safe;
                    Finish(ped);
                    return true;
                }
                catch (Exception ex)
                {
                    // Never leave the player frozen in front of a black screen
                    Main.Logger.Error("Teleporting to another player failed", ex);
                    Finish(ped);
                    return true;
                }
            });
        }

        private static void Finish(Ped ped)
        {
            Busy = false;
            ped.IsCollisionEnabled = true;
            ped.IsPositionFrozen = false;
            Screen.FadeIn(500);
        }
    }
}
