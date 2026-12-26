using GTA;
using GTA.Math;
using GTA.UI;
using RageCoop.Core;
using System;
using System.Collections.Generic;

namespace RageCoop.Client
{
    /// <summary>
    /// Missions only look at the leader's character. When a helper stands at an objective, the leader is
    /// put there for a moment, behind a still camera, and back again as soon as the mission has noticed.
    /// </summary>
    internal static class ObjectiveProxy
    {
        private const int WaitMs = 10000;
        /// <summary>At least this long, so the mission sees the leader more than once.</summary>
        private const int MinStayMs = 150;
        private const int MaxStayMs = 800;
        private const int MaxTakenMs = 20000;

        private enum Phase { Idle, Waiting, Away, Taken }

        private static Phase _phase;
        private static int _since, _helper;
        private static Vector3 _spot, _home;
        private static float _heading, _camHeading, _camPitch;
        private static Camera _camera;

        /// <summary>The leader isn't really where their character is right now.</summary>
        public static bool Away => _phase == Phase.Away;

        public static void Reset()
        {
            if (_phase == Phase.Away) { GoHome(); }
            ReleaseView();
            _phase = Phase.Idle;
        }

        public static void Request(int helper, Vector3 spot)
        {
            if (_phase != Phase.Idle || !Main.Settings.HelpersCompleteObjectives || !IsObjective(spot)
                || spot.DistanceTo(Main.PlayerPosition) > StoryRules.LeaderRange) { StorySync.Send(StoryActionType.Refused, helper, spot); return; }
            _helper = helper;
            _spot = spot;
            Enter(Phase.Waiting);
        }

        public static void Tick()
        {
            var waited = Environment.TickCount - _since;
            switch (_phase)
            {
                case Phase.Waiting:
                    // Somebody else did it, or the helper walked on
                    if (!IsObjective(_spot) || !HelperIsThere) { _phase = Phase.Idle; }
                    else if (LeaderIsFree) { Go(); }
                    else if (waited > WaitMs) { Finish(false); }
                    break;

                case Phase.Away:
                    if (Main.P.IsDead) { ReleaseView(); _phase = Phase.Idle; }
                    else if (!Game.Player.CanControlCharacter || Game.IsCutsceneActive || StorySync.IsSwitching)
                    {
                        // The mission took over: it wants to show something with the leader in it
                        ReleaseView();
                        Enter(Phase.Taken);
                    }
                    else if (waited > MinStayMs && !IsObjective(_spot)) { GoHome(); Finish(true); }
                    else if (waited > MaxStayMs) { GoHome(); Finish(false); }
                    // Tap the button, for objectives that want one
                    else if (waited / 100 % 2 == 1) { Game.SetControlValueNormalized(Control.Context, 1); }
                    break;

                case Phase.Taken:
                    if (Main.P.IsDead || waited > MaxTakenMs) { _phase = Phase.Idle; }
                    else if (Game.Player.CanControlCharacter && !Game.IsCutsceneActive && !StorySync.IsSwitching)
                    {
                        // Bring them back, unless the mission put them somewhere else
                        if (!Main.P.IsInVehicle() && Main.PlayerPosition.DistanceTo(_spot) < 5) { MoveHome(); }
                        Finish(true);
                    }
                    break;
            }
        }

        private static bool HelperIsThere => EntityPool.GetPedByID(_helper)?.Position.DistanceTo(_spot) < StoryRules.ActRange + 2;

        private static bool LeaderIsFree
        {
            get
            {
                var p = Main.P;
                return !p.IsDead && !Riding.Active && !p.IsInVehicle() && !p.IsGettingIntoVehicle && !p.IsInCombat && !p.IsShooting && !p.IsAiming && !p.IsReloading && !p.IsInCover
                    && !p.IsRagdoll && !p.IsFalling && !p.IsInAir && !p.IsClimbing && !p.IsSwimming && Game.Player.CanControlCharacter
                    && !Game.IsCutsceneActive && !StorySync.IsSwitching && World.RenderingCamera?.Exists() != true && !Screen.IsFadedOut && !Screen.IsFadingOut;
            }
        }

        private static bool IsObjective(Vector3 spot)
        {
            foreach (var b in World.GetAllBlips(BlipSprite.Standard))
            {
                if (b.Position.DistanceTo(spot) < 1) { return true; }
            }
            return false;
        }

        private static void Go()
        {
            var p = Main.P;
            _home = p.Position;
            _heading = p.Heading;
            _camHeading = GameplayCamera.RelativeHeading;
            _camPitch = GameplayCamera.RelativePitch;
            _camera = World.CreateCamera(GameplayCamera.Position, GameplayCamera.Rotation, GameplayCamera.FieldOfView);
            World.RenderingCamera = _camera;
            p.PositionNoOffset = _spot + new Vector3(0, 0, 0.1f);
            Enter(Phase.Away);
        }

        private static void GoHome()
        {
            MoveHome();
            ReleaseView();
        }

        private static void MoveHome()
        {
            Main.P.PositionNoOffset = _home;
            Main.P.Heading = _heading;
        }

        private static void ReleaseView()
        {
            if (_camera == null) { return; }
            World.RenderingCamera = null;
            _camera.Delete();
            _camera = null;
            GameplayCamera.RelativeHeading = _camHeading;
            GameplayCamera.RelativePitch = _camPitch;
        }

        private static void Finish(bool done)
        {
            _phase = Phase.Idle;
            StorySync.Send(done ? StoryActionType.Done : StoryActionType.Refused, _helper, _spot);
            Main.Logger.Debug($"Story: objective for a helper at {_spot}, done: {done}");
        }

        private static void Enter(Phase phase)
        {
            _phase = phase;
            _since = Environment.TickCount;
        }
    }
}
