using GTA;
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

        public static void Tick()
        {
            var ped = Main.P;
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
            target = World.GetNearbyVehicles(ped, ChooseOurselvesRange).Where(PlayerDrives)
                .OrderBy(x => x.Position.DistanceTo(ped.Position)).FirstOrDefault();
            if (target == null) { return; }
            _pressed = null;
            Choose(ped, target);
        }

        private static void Choose(Ped ped, Vehicle target)
        {
            var free = SyncRules.NoSeat;
            for (int i = 0; i < target.PassengerCapacity; i++)
            {
                if (target.IsSeatFree((VehicleSeat)i)) { free = i; break; }
            }
            var seat = SyncRules.ChooseSeat(PlayerDrives(target), free);
            if (seat == null) { return; }
            if (seat == SyncRules.NoSeat) { ped.Task.ClearAll(); return; }
            ped.Task.EnterVehicle(target, (VehicleSeat)seat.Value, -1, 2f, EnterVehicleFlags.None);
            _wasEntering = true;
        }

        /// <summary>Another player sits at the wheel or is about to.</summary>
        private static bool PlayerDrives(Vehicle v)
        {
            var driver = v.Driver;
            if (driver != null && driver != Main.P && !driver.IsDead && EntityPool.GetPedByHandle(driver.Handle)?.IsPlayer == true) { return true; }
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
