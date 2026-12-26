using GTA;
using GTA.Math;
using System.Diagnostics;

namespace RageCoop.Client
{
    /// <summary>
    /// 
    /// </summary>
    public abstract class SyncedEntity
    {

        /// <summary>
        /// Indicates whether the current player is responsible for syncing this entity.
        /// </summary>
        public bool IsLocal
        {
            get => OwnerID == Main.LocalPlayerID;
        }

        /// <summary>
        /// Network ID for this entity
        /// </summary>
        public int ID { get; internal set; }


        private int _ownerID;
        /// <summary>
        /// 
        /// </summary>
        public int OwnerID
        {
            get => _ownerID;
            internal set
            {
                if (value == _ownerID && Owner != null) { return; }
                _ownerID = value;
                Owner = PlayerList.GetPlayer(value);
                // Only the player's own ped is their character, not every NPC they own
                if (this is SyncedPed && Owner != null && ID == value)
                {
                    Owner.Character = ((SyncedPed)this);
                }
            }
        }

        internal virtual Player Owner { get; private set; }
        /// <summary>
        /// 
        /// </summary>
        public bool IsOutOfSync
        {
            get => LastSyncedStopWatch.ElapsedMilliseconds > TimeoutMs && ID != 0;
        }
        /// <summary>
        /// Removals are announced, so this only catches owners that went silent or are out of range.
        /// </summary>
        protected virtual int TimeoutMs => 30000;

        /// <summary>Spawned by a script (mission, shop...) in its owner's game.</summary>
        internal bool Scripted { get; set; }
        /// <summary>We keep this entity from being cleaned up by the game.</summary>
        internal bool Held { get; set; }
        /// <summary>Controlled by another player, but the entity belongs to a script in our game.</summary>
        internal bool Adopted { get; set; }
        /// <summary>Where it was when we first saw it.</summary>
        internal Vector3 FirstPosition { get; set; }
        internal int? WaitingSince { get; set; }

        internal bool IsReady
        {
            get => LastSynced > 0 || LastFullSynced == 0;
        }
        internal bool IsInvincible { get; set; } = false;
        internal bool NeedUpdate
        {
            get => LastSynced >= LastUpdated;
        }
        #region LAST STATE
        /// <summary>
        /// Last time a new sync message arrived.
        /// </summary>
        public ulong LastSynced { get; set; } = 0;
        /// <summary>
        /// Last time a new sync message arrived.
        /// </summary>
        public ulong LastFullSynced { get; internal set; } = 0;
        /// <summary>
        /// Last time the local entity has been updated,
        /// </summary>
        public ulong LastUpdated { get; set; } = 0;


        internal Stopwatch LastSentStopWatch { get; set; } = Stopwatch.StartNew();
        #endregion

        public bool SendNextFrame { get; set; } = false;
        public bool SendFullNextFrame { get; set; } = false;

        /// <summary>
        /// 
        /// </summary>
        protected internal bool _lastFrozen = false;
        internal Model Model { get; set; }
        internal Vector3 Position { get; set; }
        internal Vector3 Rotation { get; set; }
        internal Quaternion Quaternion { get; set; }
        internal Vector3 Velocity { get; set; }
        public Stopwatch LastSyncedStopWatch = new Stopwatch();
        internal abstract void Update();

        #region FIXED TO SOMETHING
        private bool _holding;
        private Vector3 _heldAt, _heldAngles;
        /// <summary>Fix our copy to another entity, so that the two don't push each other around.</summary>
        protected void Hold(Entity e, Entity parent, Vector3 offset, Vector3 angles)
        {
            if (_holding && e.IsAttachedTo(parent) && offset.DistanceTo(_heldAt) < 0.02f && angles.DistanceTo(_heldAngles) < 1) { return; }
            _holding = true;
            _heldAt = offset;
            _heldAngles = angles;
            Attachments.Attach(e, parent, offset, angles, false);
        }
        /// <returns>True if it was fixed to something until now</returns>
        internal bool LetGo(Entity e)
        {
            if (!_holding) { return false; }
            _holding = false;
            Attachments.Detach(e);
            return true;
        }
        #endregion

        internal void PauseUpdate(ulong frames)
        {
            LastUpdated = Main.Ticked + frames;
        }
        protected Vector3 Predict(Vector3 input)
        {
            // Don't let things fly off when no updates arrive
            var elapsed = System.Math.Min(LastSyncedStopWatch.ElapsedMilliseconds, StaleMs);
            return (Owner.PacketTravelTime + 0.001f * elapsed) * Velocity + input;
        }
        protected const int StaleMs = 500;
        protected bool IsStale => LastSyncedStopWatch.ElapsedMilliseconds > StaleMs;
        private float _accumulatedOff = 0;
        protected bool IsOff(float thisOff, float tolerance = 3, float limit = 30)
        {
            _accumulatedOff += thisOff - tolerance;
            if (_accumulatedOff < 0) { _accumulatedOff = 0; }
            else if (_accumulatedOff >= limit)
            {
                _accumulatedOff = 0;
                return true;
            }
            return false;
        }
    }
}
