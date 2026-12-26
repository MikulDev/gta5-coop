using GTA;
using GTA.Math;
using GTA.Native;
using RageCoop.Core;
using System;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// The owner (whoever drives it, or drove it last) decides a vehicle's damage. Everybody else's copy
    /// takes none of its own and only shows what the owner reports.
    /// </summary>
    public partial class SyncedVehicle
    {
        private bool _protected;
        /// <summary>Bullet, fire, explosion, collision, melee as they were before, e.g. set by a mission.</summary>
        private bool[] _ownProofs;
        private VehicleDamageModel _shownDamage;
        private byte[] _shownDents;
        private int _dentTries;
        private const int MaxDentTries = 10;
        /// <summary>How often we started over because the copy looked worse than the original.</summary>
        private int _dentRestarts;
        private const int MaxDentRestarts = 3;
        private float _dentForce = 1;

        internal void SetProtected(bool on)
        {
            if (_protected == on || MainVehicle?.Exists() != true) { return; }
            _protected = on;
            var v = MainVehicle;
            if (on)
            {
                _ownProofs = new[] { v.IsBulletProof, v.IsFireProof, v.IsExplosionProof, v.IsCollisionProof, v.IsMeleeProof };
                // From here on it changes only through us, so this is what the copy shows
                _shownDamage = v.GetVehicleDamageModel();
                _shownDents = MeasureDents();
            }
            v.IsBulletProof = on || _ownProofs[0];
            v.IsFireProof = on || _ownProofs[1];
            v.IsExplosionProof = on || _ownProofs[2];
            v.IsCollisionProof = on || _ownProofs[3];
            v.IsMeleeProof = on || _ownProofs[4];
        }

        /// <summary>The game entity was replaced by one we haven't protected yet.</summary>
        internal void ForgetProtection() => _protected = false;

        private Vector3[] DentOffsets()
        {
            var (min, max) = MainVehicle.Model.Dimensions;
            var center = (min + max) * 0.5f;
            var half = (max - min) * 0.5f;
            return SyncRules.DentPoints.Select(p => new Vector3(center.X + p.X * half.X, center.Y + p.Y * half.Y, center.Z + p.Z * half.Z)).ToArray();
        }

        internal byte[] MeasureDents()
        {
            return DentOffsets().Select(o => SyncRules.EncodeDent(
                Function.Call<Vector3>(Hash.GET_VEHICLE_DEFORMATION_AT_POS, MainVehicle.Handle, o.X, o.Y, o.Z).Length())).ToArray();
        }

        private void ApplyDamage()
        {
            if (Dents == null) { return; }
            if (SyncRules.WasRepaired(_shownDamage, _shownDents, DamageModel, Dents))
            {
                MainVehicle.Repair();
                _shownDents = new byte[Dents.Length];
                _dentTries = _dentRestarts = 0;
            }
            else if (!Dents.SequenceEqual(_shownDents)) { _dentTries = 0; }

            MainVehicle.SetDamageModel(DamageModel);
            ApplyDents();
            // What the owner reported, not what we measure: side effects of denting mustn't look like repairs
            _shownDamage = DamageModel;
            _shownDents = Dents;

            // Last, because denting costs health
            MainVehicle.EngineHealth = EngineHealth;
            MainVehicle.BodyHealth = BodyHealth;
            MainVehicle.PetrolTankHealth = PetrolTankHealth;
        }

        /// <summary>
        /// The game can only add dents by hitting the vehicle, and how much one hit does depends on the
        /// model. So get closer with every update, for a limited number of tries.
        /// </summary>
        private void ApplyDents()
        {
            var offsets = DentOffsets();
            var current = MeasureDents();
            if (_dentRestarts < MaxDentRestarts && SyncRules.IsOverdone(current, Dents))
            {
                // Dents can't be taken back one by one
                _dentRestarts++;
                _dentTries = 0;
                _dentForce /= 3;
                MainVehicle.Repair();
                MainVehicle.SetDamageModel(DamageModel);
                current = MeasureDents();
            }
            if (_dentTries >= MaxDentTries || Dents.All(x => x == 0)) { return; }
            _dentTries++;
            var missing = Enumerable.Range(0, Dents.Length).Where(i => Dents[i] - current[i] > 10).ToArray();
            if (missing.Length == 0) { _dentTries = MaxDentTries; return; }
            SetProtected(false);
            foreach (var i in missing)
            {
                var o = offsets[i];
                var damage = Math.Min(200f, (Dents[i] - current[i]) * SyncRules.DentUnit * 200f) * _dentForce;
                Function.Call(Hash.SET_VEHICLE_DAMAGE, MainVehicle.Handle, o.X, o.Y, o.Z, damage, 1000f, true);
            }
            SetProtected(true);
        }
    }
}
