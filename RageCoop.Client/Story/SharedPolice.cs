using GTA;
using RageCoop.Core;
using System;

namespace RageCoop.Client
{
    /// <summary>
    /// Missions turn the police off, or on, for the leader only. Near the mission, followers get the same treatment.
    /// </summary>
    internal static class SharedPolice
    {
        private const int NormalMax = 5;
        private static bool _sharing;
        private static int _leaderBefore;

        public static void Tick(Packets.StoryState leader, float distance)
        {
            if (!leader.InMission || distance > StoryRules.SharedPoliceRange) { Release(); return; }
            if (!_sharing) { _sharing = true; _leaderBefore = leader.Wanted; }
            if (Game.MaxWantedLevel != leader.Wanted) { Game.MaxWantedLevel = leader.Wanted; }
            var mine = Game.Player.WantedLevel;
            var wanted = StoryRules.SharedWanted(mine, leader.Wanted, _leaderBefore);
            _leaderBefore = leader.Wanted;
            if (wanted != mine) { Game.Player.WantedLevel = wanted; }
        }

        public static void Release()
        {
            if (!_sharing) { return; }
            _sharing = false;
            Game.MaxWantedLevel = NormalMax;
        }
    }
}
