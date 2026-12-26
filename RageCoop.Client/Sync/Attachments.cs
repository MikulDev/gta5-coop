using GTA;
using GTA.Math;
using GTA.Native;
using RageCoop.Core;

namespace RageCoop.Client
{
    /// <summary>
    /// People and vehicles that are fixed to another one, e.g. a dog in the back of a van or a car on a trailer.
    /// Moving both separately makes them collide with each other all the time.
    /// </summary>
    internal static class Attachments
    {
        /// <summary>Whether one of our entities is fixed to something the others know too.</summary>
        public static bool TryRead(Entity e, out Attachment attachment)
        {
            attachment = default;
            if (!e.IsAttached()) { return false; }
            var parent = e.AttachedEntity;
            if (parent == null || parent == e) { return false; }
            var sync = parent is Vehicle ? EntityPool.GetVehicleByHandle(parent.Handle) : parent is Ped ? (SyncedEntity)EntityPool.GetPedByHandle(parent.Handle) : null;
            // Trailers have to swing around
            if (sync == null || PullsTrailer(e) || PullsTrailer(parent)) { return false; }
            attachment = new Attachment
            {
                ParentID = sync.ID,
                Offset = parent.GetPositionOffset(e.Position),
                Rotation = SyncRules.RelativeRotation(parent.Quaternion, e.Quaternion),
            };
            return true;
        }

        private static bool PullsTrailer(Entity e) => e is Vehicle && Function.Call<bool>(Hash.IS_VEHICLE_ATTACHED_TO_TRAILER, e.Handle);

        public static Entity FindParent(int id)
        {
            var parent = (Entity)EntityPool.GetVehicleByID(id)?.MainVehicle ?? EntityPool.GetPedByID(id)?.MainPed;
            return parent?.Exists() == true ? parent : null;
        }

        public static void Attach(Entity e, Entity parent, Vector3 offset, Vector3 angles, bool collision)
        {
            const int wholeEntity = -1, rotationOrder = 2;
            Function.Call(Hash.ATTACH_ENTITY_TO_ENTITY, e.Handle, parent.Handle, wholeEntity, offset.X, offset.Y, offset.Z, angles.X, angles.Y, angles.Z,
                false, false, collision, true, rotationOrder, true, 0);
        }

        /// <summary>Let go, without bumping into the former parent.</summary>
        public static void Detach(Entity e)
        {
            if (e?.Exists() != true) { return; }
            if (e.IsAttached()) { Function.Call(Hash.DETACH_ENTITY, e.Handle, true, true); }
            // Also if the game let go of it already
            e.IsCollisionEnabled = true;
        }

        /// <summary>
        /// The game doesn't draw what it believes to be outside while we are inside. That happens to entities that
        /// were created before the interior was loaded.
        /// </summary>
        public static void EnsureRoom(Entity e)
        {
            var interior = Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, Main.P.Handle);
            if (interior == 0 || Function.Call<int>(Hash.GET_ROOM_KEY_FROM_ENTITY, e.Handle) != 0) { return; }
            var pos = e.Position;
            if (Function.Call<int>(Hash.GET_INTERIOR_AT_COORDS, pos.X, pos.Y, pos.Z) != interior) { return; }
            var room = Function.Call<int>(Hash.GET_ROOM_KEY_FROM_ENTITY, Main.P.Handle);
            if (room != 0) { Function.Call(Hash.FORCE_ROOM_FOR_ENTITY, e.Handle, interior, room); }
        }
    }
}
