using GTA;
using GTA.Native;
using RageCoop.Core;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// The first player to enter a vehicle drives, the next ones ride along. GTA only knows the driver's seat:
    /// next to a friend at the wheel, the normal "enter vehicle" button would do nothing or drag them out.
    /// </summary>
    internal static class PassengerSeat
    {
        /// <summary>How long after the press the game may take to choose a vehicle.</summary>
        private const int GiveUpMs = 1000;
        /// <summary>After this long the game isn't going to, e.g. because a friend is at the wheel.</summary>
        private const int ChooseOurselvesMs = 250;
        private const float ChooseOurselvesRange = 6;

        private static int? _pressed;
        private static bool _wasEntering;
        /// <summary>On the way to a vehicle without a free seat.</summary>
        private static Vehicle _boarding;
        private static int _boardingSince;
        private const int BoardMs = 5000;
        private const float BoardRange = 1.5f;

        public static void Tick()
        {
            var ped = Main.P;
            if (_boarding != null) { KeepBoarding(ped); return; }
            var target = ped.VehicleTryingToEnter;
            var wasEntering = _wasEntering;
            _wasEntering = target != null;

            if (!Main.Settings.RideAlongWithFriends || ped.IsInVehicle() || ped.IsDead) { _pressed = null; return; }

            if (Game.IsControlJustPressed(Control.Enter))
            {
                // Pressed while already on the way: that's the player changing their mind, leave it to the game
                _pressed = wasEntering || Main.MainChat.Focused || Menus.CoopMenu.MenuPool.AreAnyVisible ? (int?)null : System.Environment.TickCount;
            }

            if (target != null)
            {
                _pressed = null;
                // Checked all the way: a friend may be faster and take the wheel
                if (ped.GetSeatTryingToEnter() == VehicleSeat.Driver) { Choose(ped, target); }
                return;
            }

            if (_pressed == null) { return; }
            var waited = System.Environment.TickCount - _pressed.Value;
            if (waited > GiveUpMs) { _pressed = null; return; }
            if (waited < ChooseOurselvesMs || !Game.Player.CanControlCharacter) { return; }
            target = World.GetNearbyVehicles(ped, ChooseOurselvesRange).Where(FriendDrives)
                .OrderBy(x => x.Position.DistanceTo(ped.Position)).FirstOrDefault();
            if (target == null) { return; }
            _pressed = null;
            Choose(ped, target);
        }

        private static void Choose(Ped ped, Vehicle target)
        {
            var seat = SyncRules.ChooseSeat(FriendDrives(target), Riding.FreeSeat(target));
            if (seat == null) { return; }
            if (seat == SyncRules.NoSeat) { Board(ped, target); return; }
            ped.Task.EnterVehicle(target, (VehicleSeat)seat.Value, -1, 2f, EnterVehicleFlags.None);
            _wasEntering = true;
        }

        /// <summary>All seats are taken: walk up to it and share one.</summary>
        public static void Board(Ped ped, Vehicle v)
        {
            _boarding = v;
            _boardingSince = System.Environment.TickCount;
            ped.Task.ClearAll();
            const float run = 2;
            Function.Call(Hash.TASK_GO_TO_ENTITY, ped.Handle, v.Handle, BoardMs, 0.5f, run, 1073741824f, 0);
        }

        private static void KeepBoarding(Ped ped)
        {
            var v = _boarding;
            var gaveUp = !v.Exists() || v.IsDead || ped.IsDead || ped.IsInVehicle() || ped.IsRagdoll || Game.IsCutsceneActive
                || System.Environment.TickCount - _boardingSince > BoardMs || Game.IsControlJustPressed(Control.Enter) || Game.IsControlJustPressed(Control.Jump);
            if (!gaveUp && Distance(ped, v) > BoardRange) { return; }
            _boarding = null;
            if (gaveUp) { if (!ped.IsInVehicle()) { ped.Task.ClearAll(); } return; }
            Riding.Share(v);
        }

        /// <summary>From the outside of the vehicle, not its middle.</summary>
        private static float Distance(Ped ped, Vehicle v)
        {
            var at = v.GetPositionOffset(ped.Position);
            var (min, max) = v.Model.Dimensions;
            var x = System.Math.Max(0, System.Math.Max(min.X - at.X, at.X - max.X));
            var y = System.Math.Max(0, System.Math.Max(min.Y - at.Y, at.Y - max.Y));
            return (float)System.Math.Sqrt(x * x + y * y);
        }

        /// <summary>Another player or a mission character on our side sits at the wheel or is about to.</summary>
        public static bool FriendDrives(Vehicle v)
        {
            var driver = v.Driver;
            if (driver != null && driver != Main.P && !driver.IsDead && EntityPool.GetPedByHandle(driver.Handle)?.IsFriend == true) { return true; }
            var id = EntityPool.GetVehicleByHandle(v.Handle)?.ID;
            if (id == null) { return false; }
            foreach (var o in WorldSync.Others)
            {
                var p = EntityPool.GetPedByID(o.ID);
                // 4: sitting, 5: getting in
                if (p != null && p.VehicleID == id && p.Seat == VehicleSeat.Driver && (p.Speed == 4 || (p.Speed == 5 && SyncRules.Outranks(o.ID, o.IsHost, WorldSync.Me.ID, WorldSync.Me.IsHost)))) { return true; }
            }
            return false;
        }
    }
}
