using GTA.Math;
using System.Collections.Generic;

namespace RageCoop.Core
{
    /// <summary>
    /// Decisions about the shared story. One player, the leader, runs the story missions; the others help.
    /// </summary>
    internal static class StoryRules
    {
        /// <summary>How close a helper has to be to an objective to complete it for the leader.</summary>
        public const float ActRange = 4;
        /// <summary>This close counts as having arrived, no button needed.</summary>
        public const float ArriveRange = 2;
        /// <summary>After walking this far away from an objective, arriving there counts again.</summary>
        public const float RearmRange = 8;
        /// <summary>The leader must be around. Further away, missions tend to fail for leaving the area.</summary>
        public const float LeaderRange = 150;
        /// <summary>This close to the leader's mission, the police treat a helper like the leader.</summary>
        public const float SharedPoliceRange = 300;

        /// <summary>Doors this close to the leader open for helpers, even if the mission locked them behind the leader.</summary>
        public const float LeaderDoorRange = 40;

        /// <summary>What a mission trigger's type says about how it starts.</summary>
        public const int TriggerAtLocation = 0, TriggerOnSwitch = 1, TriggerNever = 2;

        public static bool CanDisableTrigger(int type) => type == TriggerAtLocation || type == TriggerOnSwitch;

        /// <summary>Index of the nearest point objective within reach, or -1.</summary>
        public static int FindObjective(IList<StoryMarker> markers, Vector3 position, float range)
        {
            var best = -1;
            var bestDistance = range;
            for (int i = 0; i < markers.Count; i++)
            {
                if (!markers[i].IsPoint) { continue; }
                var d = markers[i].Position.DistanceTo(position);
                if (d <= bestDistance) { best = i; bestDistance = d; }
            }
            return best;
        }

        /// <summary>
        /// Whether a helper just arrived at an objective. Each arrival counts once: some objectives need
        /// the leader in person, and trying those over and over would keep pulling them away.
        /// </summary>
        /// <param name="tried">Where it was last tried. Updated by this call</param>
        public static bool Arrives(Vector3 helper, Vector3 leader, Vector3 objective, ref Vector3? tried)
        {
            if (tried != null && helper.DistanceTo(tried.Value) > RearmRange) { tried = null; }
            if (helper.DistanceTo(objective) > ArriveRange || (tried != null && tried.Value.DistanceTo(objective) < 1)) { return false; }
            // The leader is there themselves
            if (leader.DistanceTo(objective) <= ActRange) { return false; }
            tried = objective;
            return true;
        }

        /// <summary>
        /// A helper's stars near the leader's mission. Never more than the leader has, as many missions turn the
        /// police off for the leader only. New stars of the leader count for both.
        /// </summary>
        public static int SharedWanted(int mine, int leader, int leaderBefore)
        {
            return leader > leaderBefore ? leader : System.Math.Min(mine, leader);
        }

        /// <summary>The game's door states 1, 2 and 4 are different ways of being locked.</summary>
        public static bool IsLocked(int doorState) => doorState == 1 || doorState == 2 || doorState == 4;

        /// <summary>
        /// Whether a dead copy of somebody else's character counts as a kill. The copy may also have fallen, drowned
        /// or been hit by a car that is only in the way here, which must not fail the other player's mission.
        /// </summary>
        public static bool CountsAsKill(bool ally, bool killedByUs) => killedByUs && !ally;

        public static bool SameMarkers(IList<StoryMarker> a, IList<StoryMarker> b)
        {
            if (a.Count != b.Count) { return false; }
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Color != b[i].Color || a[i].IsPoint != b[i].IsPoint || a[i].Sprite != b[i].Sprite || a[i].EntityID != b[i].EntityID || a[i].Route != b[i].Route
                    || a[i].Position.DistanceTo(b[i].Position) > 0.5f) { return false; }
            }
            return true;
        }
    }

    internal struct StoryMarker
    {
        public Vector3 Position;
        public byte Color;
        public ushort Sprite;
        /// <summary>The synced person or vehicle it belongs to, or 0.</summary>
        public int EntityID;
        /// <summary>The leader's navigation leads there.</summary>
        public bool Route;
        /// <summary>A place to go to, as opposed to a person or vehicle.</summary>
        public bool IsPoint;
    }
}
