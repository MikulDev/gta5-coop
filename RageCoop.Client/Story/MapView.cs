using GTA;
using GTA.Native;
using GTA.UI;
using System;

namespace RageCoop.Client
{
    /// <summary>
    /// After scenes with their own camera, e.g. changing clothes, the game can be left believing that we are still in
    /// a room, or loading the map around another place. Then everything outside is missing.
    /// </summary>
    internal static class MapView
    {
        private const int Interval = 500, WrongForMs = 1500;
        /// <summary>If it stays that way, it has its reasons.</summary>
        private const int MaxAttempts = 3;
        private static int _last, _attempts;
        private static int? _wrongSince;

        public static void Tick()
        {
            var now = Environment.TickCount;
            if (now - _last < Interval) { return; }
            _last = now;
            // Missions may do these things on purpose
            if (StorySync.Leading || !IsNormalPlay) { _wrongSince = null; return; }
            if (!IsWrong()) { _wrongSince = null; _attempts = 0; return; }
            if (_attempts >= MaxAttempts) { return; }
            if (_wrongSince == null) { _wrongSince = now; return; }
            if (now - _wrongSince.Value < WrongForMs) { return; }
            _wrongSince = null;
            _attempts++;
            Repair("automatically");
        }

        public static void Repair(string why)
        {
            Main.Logger.Info($"Repairing the map view ({why}): {Describe()}");
            var p = Main.P.Handle;
            Function.Call(Hash.CLEAR_FOCUS);
            if (Function.Call<bool>(Hash.IS_NEW_LOAD_SCENE_ACTIVE)) { Function.Call(Hash.NEW_LOAD_SCENE_STOP); }
            if (InteriorHere == 0)
            {
                Function.Call(Hash.CLEAR_ROOM_FOR_ENTITY, p);
                Function.Call(Hash.CLEAR_ROOM_FOR_GAME_VIEWPORT);
            }
        }

        /// <summary>We can walk around and look through the normal camera.</summary>
        public static bool IsNormalPlay => !Main.P.IsDead && Game.Player.CanControlCharacter && !Game.IsCutsceneActive && !StorySync.IsSwitching
            && !Screen.IsFadedOut && !Screen.IsFadingOut && !Screen.IsFadingIn && Function.Call<bool>(Hash.IS_GAMEPLAY_CAM_RENDERING);

        private static bool IsWrong() => !HasFocus || (TrackedInterior != 0 && InteriorHere == 0 && IsOutside);

        private static bool HasFocus => Function.Call<bool>(Hash.IS_ENTITY_FOCUS, Main.P.Handle);
        private static int TrackedInterior => Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, Main.P.Handle);
        private static int InteriorHere
        {
            get { var pos = Main.P.Position; return Function.Call<int>(Hash.GET_INTERIOR_AT_COORDS, pos.X, pos.Y, pos.Z); }
        }
        private static bool IsOutside
        {
            get { var pos = Main.P.Position; return Function.Call<bool>(Hash.IS_COLLISION_MARKED_OUTSIDE, pos.X, pos.Y, pos.Z); }
        }

        private static string Describe() => $"at {Main.P.Position}, focus on us: {HasFocus}, interior: {TrackedInterior}, interior at this place: {InteriorHere}, "
            + $"outside: {IsOutside}, loading: {Function.Call<bool>(Hash.IS_NEW_LOAD_SCENE_ACTIVE)}, normal camera: {Function.Call<bool>(Hash.IS_GAMEPLAY_CAM_RENDERING)}";
    }
}
