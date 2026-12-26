using GTA.Math;
using System;
using System.Collections.Generic;

namespace RageCoop.Core
{
    internal struct PlayerView
    {
        public int ID;
        public bool IsHost;
        public Vector3 Position;
        /// <summary>Where they're looking or driving, or zero if unknown.</summary>
        public Vector3 Forward;
        public PlayerView(int id, bool isHost, Vector3 position, Vector3 forward = default(Vector3))
        {
            ID = id; IsHost = isHost; Position = position; Forward = forward;
        }
    }

    /// <summary>
    /// The decisions every client has to make the same way for the shared world to stay consistent.
    /// Kept free of game calls so they can be tested outside GTA.
    /// </summary>
    internal static class SyncRules
    {
        /// <summary>Stop spawning ambient traffic when a higher ranked player is closer than this.</summary>
        public const float DeferEnterDistance = 150;
        /// <summary>Start again once they are further than this. The gap prevents flip-flopping.</summary>
        public const float DeferExitDistance = 220;

        /// <summary>Keep an ambient entity alive for another player within this range of it.</summary>
        public const float HoldEnterDistance = 130;
        public const float HoldExitDistance = 170;

        /// <summary>Entities further than this from their owner may be handed to a closer player.</summary>
        public const float HandoverMinOwnerDistance = 120;
        public const float HandoverMaxTargetDistance = 100;

        public const float PedMergeDistance = 4;
        public const float VehicleMergeDistance = 6;

        /// <summary>Host first, then the lower ID. Total order, so two clients never disagree.</summary>
        public static bool Outranks(int idA, bool hostA, int idB, bool hostB)
        {
            return hostA != hostB ? hostA : idA < idB;
        }

        /// <summary>Whether <paramref name="me"/> should leave traffic and pedestrian spawning to somebody else.</summary>
        public static bool ShouldDefer(PlayerView me, IEnumerable<PlayerView> others, bool deferring)
        {
            var range = deferring ? DeferExitDistance : DeferEnterDistance;
            foreach (var o in others)
            {
                if (Outranks(o.ID, o.IsHost, me.ID, me.IsHost) && o.Position.DistanceTo(me.Position) < range) { return true; }
            }
            return false;
        }

        /// <summary>
        /// Both players' scripts spawned the same thing. True if the remote copy should take over the local one.
        /// The two clients call this with the roles swapped and always get opposite answers.
        /// </summary>
        public static bool RemoteWins(bool remoteDrivenByPlayer, bool localDrivenByPlayer, bool remoteOwnerOutranksMe)
        {
            return remoteDrivenByPlayer != localDrivenByPlayer ? remoteDrivenByPlayer : remoteOwnerOutranksMe;
        }

        public static bool ShouldHold(float nearestOtherPlayer, bool holding)
        {
            return nearestOtherPlayer < (holding ? HoldExitDistance : HoldEnterDistance);
        }

        public static bool ShouldHandOver(float ownerDistance, float targetDistance)
        {
            return ownerDistance > HandoverMinOwnerDistance && targetDistance < HandoverMaxTargetDistance;
        }

        /// <summary>The player closest to a door decides its state; ties go to the lower ID.</summary>
        public static bool IsDoorAuthority(Vector3 door, PlayerView me, IEnumerable<PlayerView> others)
        {
            var mine = me.Position.DistanceTo(door);
            foreach (var o in others)
            {
                var theirs = o.Position.DistanceTo(door);
                if (theirs < mine || (theirs == mine && o.ID < me.ID)) { return false; }
            }
            return true;
        }

        /// <summary>Closer than this, a new vehicle or pedestrian is seen appearing by whoever looks that way.</summary>
        public const float PopUpVehicleDistance = 160;
        public const float PopUpPedDistance = 70;
        private const float PopUpBehindDistance = 15;

        /// <summary>
        /// GTA only hides new traffic from the player whose game creates it. Whether another player would see
        /// it appear, e.g. because they drive some way behind.
        /// </summary>
        public static bool WouldPopUp(Vector3 position, IEnumerable<PlayerView> others, float range)
        {
            foreach (var o in others)
            {
                var to = position - o.Position;
                var distance = to.Length();
                if (distance > range) { continue; }
                if (distance < PopUpBehindDistance || o.Forward == default(Vector3)) { return true; }
                // 70 degrees to either side: the camera can look a bit sideways
                if (Vector3.Dot(to, o.Forward) > 0.34f * distance * o.Forward.Length()) { return true; }
            }
            return false;
        }

        /// <summary>
        /// How fast (m/s) to push another player's vehicle towards where it should be. Gentle and limited: pushing
        /// harder shoots it through walls and other cars.
        /// </summary>
        public static float CorrectionSpeed(float distance, float speed)
        {
            return speed < 0.1f ? Math.Min(distance * 5, 10) : Math.Min(distance * 2, 4 + speed * 0.3f);
        }

        /// <summary>Pushing doesn't help, e.g. because it's stuck behind something. Put it where it belongs.</summary>
        /// <param name="offMs">How long it has been <see cref="IsOffTrack"/></param>
        public static bool ShouldSnap(float distance, float speed, int offMs) => distance > 10 || (IsOffTrack(distance, speed) && offMs > 800);
        public static bool IsOffTrack(float distance, float speed) => distance > 1.5f + speed * 0.15f;

        /// <summary>
        /// Where somebody without a seat of their own goes, in the vehicle's space. The game measures people from the
        /// hip, so standing in a closed car puts the upper body through the roof.
        /// </summary>
        /// <param name="top">Height of the vehicle's highest point</param>
        public static Vector3 RideSpot(Vector3 seat, float top, bool aircraft, bool standing)
        {
            if (!standing) { return seat; }
            // Nobody wants to stand in the rotor: on the skid instead
            if (aircraft) { return new Vector3(seat.X + (seat.X < 0 ? -0.7f : 0.7f), seat.Y, seat.Z + 0.6f); }
            return new Vector3(seat.X, seat.Y, Math.Max(top, seat.Z + 0.5f));
        }

        public const int NoSeat = -2;

        /// <summary>
        /// Where the "enter vehicle" button should lead: the first player drives, the next ones ride along.
        /// Null: let the game do its usual thing, which is the driver's seat.
        /// </summary>
        /// <param name="friendDrives">Another player or a mission ally is at the wheel or on their way there</param>
        /// <param name="freePassenger">First free passenger seat starting at the front, or <see cref="NoSeat"/></param>
        public static int? ChooseSeat(bool friendDrives, int freePassenger) => friendDrives ? freePassenger : (int?)null;

        /// <summary>Signed shortest turn from one heading to another, in degrees (-180, 180].</summary>
        public static float HeadingDelta(float from, float to)
        {
            var d = (to - from) % 360f;
            if (d > 180f) { d -= 360f; }
            else if (d <= -180f) { d += 360f; }
            return d;
        }

        /// <summary>Angle between two rotations in degrees (0-180).</summary>
        public static float RotationDelta(Quaternion a, Quaternion b)
        {
            var dot = Math.Abs((double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z + (double)a.W * b.W);
            return (float)(2 * Math.Acos(Math.Min(1.0, dot)) * 180 / Math.PI);
        }

        /// <summary>A rotation as seen from the parent's point of view.</summary>
        public static Quaternion RelativeRotation(Quaternion parent, Quaternion child)
        {
            // Written out, because libraries disagree about the order of multiplication
            float x = -parent.X, y = -parent.Y, z = -parent.Z, w = parent.W;
            return new Quaternion(
                w * child.X + x * child.W + y * child.Z - z * child.Y,
                w * child.Y - x * child.Z + y * child.W + z * child.X,
                w * child.Z + x * child.Y - y * child.X + z * child.W,
                w * child.W - x * child.X - y * child.Y - z * child.Z);
        }

        /// <summary>Pitch, roll and yaw in degrees, the way the game applies them by default (rotation order 2).</summary>
        public static Vector3 ToGameAngles(Quaternion q)
        {
            const double deg = 180 / Math.PI;
            double x = q.X, y = q.Y, z = q.Z, w = q.W;
            var forward = new { X = 2 * (x * y - z * w), Y = 1 - 2 * (x * x + z * z), Z = 2 * (y * z + x * w) };
            var rightZ = 2 * (x * z - y * w);
            var upZ = 1 - 2 * (x * x + y * y);
            return new Vector3(
                (float)(Math.Asin(Math.Max(-1, Math.Min(1, forward.Z))) * deg),
                (float)(Math.Atan2(-rightZ, upZ) * deg),
                (float)(Math.Atan2(-forward.X, forward.Y) * deg));
        }

        /// <summary>Where dents are measured, as a share of the vehicle's half size.</summary>
        public static readonly Vector3[] DentPoints =
        {
            new Vector3(-1, 1, 0), new Vector3(0, 1, 0), new Vector3(1, 1, 0),
            new Vector3(-1, 0.5f, 0), new Vector3(1, 0.5f, 0),
            new Vector3(-1, 0, 0), new Vector3(1, 0, 0),
            new Vector3(-1, -0.5f, 0), new Vector3(1, -0.5f, 0),
            new Vector3(-1, -1, 0), new Vector3(0, -1, 0), new Vector3(1, -1, 0),
            new Vector3(0, 0.6f, 1), new Vector3(0, 0, 1), new Vector3(0, -0.6f, 1)
        };
        public const float DentUnit = 0.004f;
        /// <summary>Far more dented than it should be, which looks like a crushed can.</summary>
        public static bool IsOverdone(byte[] shown, byte[] wanted)
        {
            for (int i = 0; i < Math.Min(shown.Length, wanted.Length); i++) { if (shown[i] > wanted[i] + 25 + wanted[i] / 2) { return true; } }
            return false;
        }

        public static byte EncodeDent(float metres) => (byte)Math.Max(0, Math.Min(255, Math.Round(metres / DentUnit)));

        /// <summary>
        /// Whether the owner's vehicle lost damage we already show. Damage can only be taken back by
        /// repairing. Compares with what was last shown, so a missed update doesn't matter.
        /// </summary>
        public static bool WasRepaired(VehicleDamageModel shown, byte[] shownDents, VehicleDamageModel now, byte[] nowDents)
        {
            if ((shown.BrokenDoors & ~now.BrokenDoors) != 0 || (shown.BrokenWindows & ~now.BrokenWindows) != 0) { return true; }
            int before = 0, after = 0;
            foreach (var d in shownDents) { before += d; }
            foreach (var d in nowDents) { after += d; }
            return before > 25 && after < before / 2;
        }

        /// <summary>
        /// Spawn density (0-1) for a population count. Fades out near the limit instead of
        /// spawning entities and deleting them again.
        /// </summary>
        public static float DensityFor(int count, int limit)
        {
            if (limit < 0) { return 1; }
            if (count >= limit) { return 0; }
            return Math.Min(1f, (limit - count) / Math.Max(1f, limit * 0.3f));
        }
    }
}
