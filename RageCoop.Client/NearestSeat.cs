using GTA;
using RageCoop.Core;
using System;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// GTA always sends the player to the driver's seat, and the passenger key only exists on the keyboard.
    /// On a controller, make the normal "enter vehicle" button pick the nearest seat instead.
    /// </summary>
    internal static class NearestSeat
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

            if (!Main.Settings.NearestSeatOnController || ped.IsInVehicle() || ped.IsDead) { _pressed = null; return; }

            if (Game.IsControlJustPressed(Control.Enter) && Game.LastInputMethod == InputMethod.GamePad)
            {
                // Pressed while already on the way: that's the player changing their mind, leave it to the game
                _pressed = wasEntering || Main.MainChat.Focused || Menus.CoopMenu.MenuPool.AreAnyVisible ? (int?)null : Environment.TickCount;
            }
            if (_pressed == null) { return; }

            var waited = Environment.TickCount - _pressed.Value;
            if (target == null)
            {
                if (waited > GiveUpMs) { _pressed = null; return; }
                if (waited < ChooseOurselvesMs || !Game.Player.CanControlCharacter) { return; }
                target = World.GetNearbyVehicles(ped, ChooseOurselvesRange).Where(HasPlayer)
                    .OrderBy(x => x.Position.DistanceTo(ped.Position)).FirstOrDefault();
                if (target == null) { return; }
            }
            _pressed = null;

            var free = Enumerable.Range(0, Math.Max(0, target.PassengerCapacity)).Where(x => target.IsSeatFree((VehicleSeat)x)).ToArray();
            var seat = SyncRules.ChooseSeat(HasPlayer(target), target.Occupants.Any(x => !x.IsDead),
                (int)ped.GetNearestSeat(target), free.Length > 0 ? free[0] : SyncRules.NoSeat);
            if (seat == null) { return; }
            if (seat == SyncRules.NoSeat) { ped.Task.ClearAll(); return; }
            ped.Task.EnterVehicle(target, (VehicleSeat)seat.Value, -1, 2f, EnterVehicleFlags.None);
            _wasEntering = true;
        }

        private static bool HasPlayer(Vehicle v)
        {
            return v.Occupants.Any(x => EntityPool.GetPedByHandle(x.Handle)?.IsPlayer == true);
        }
    }
}
