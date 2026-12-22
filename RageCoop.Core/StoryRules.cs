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
        /// <summary>The leader must be around. Further away, missions tend to fail for leaving the area.</summary>
        public const float LeaderRange = 150;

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

        public static bool SameMarkers(IList<StoryMarker> a, IList<StoryMarker> b)
        {
            if (a.Count != b.Count) { return false; }
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Color != b[i].Color || a[i].IsPoint != b[i].IsPoint || a[i].Position.DistanceTo(b[i].Position) > 0.5f) { return false; }
            }
            return true;
        }
    }

    internal struct StoryMarker
    {
        public Vector3 Position;
        public byte Color;
        /// <summary>A place to go to, as opposed to a person or vehicle.</summary>
        public bool IsPoint;
    }
}
