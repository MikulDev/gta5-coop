using GTA;
using RageCoop.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RageCoop.Client
{
    /// <summary>
    /// The few variables of the game's own scripts that decide whether a story mission may start.
    /// Their places change with every game update, so nothing is touched unless version and contents match.
    /// </summary>
    internal static unsafe class ScriptGlobals
    {
        private const string SupportedVersion = "1.0.3889.0";

        // Who may run a mission or activity right now. The game asks here before starting any.
        private const int RequestCount = 44882, SlotOwner = 44883, SlotThread = 44884, Requests = 44888, SlotType = 44921;
        private const int SlotFree = 15, SlotStoryMission = 0, SlotStoryMission2 = 2, SlotStoryMission3 = 3; // Missions differ in what else they allow
        private const int SlotRandomEvent = 5; // Shops and games stay open, but strangers with missions wait
        private const int OurToken = 0x7F0C0099;

        // Story missions that are waiting for the player to come and start them
        private const int TriggerCount = 99393, Triggers = 99394, TriggerSize = 17, MaxTriggers = 8;
        private const int TriggerActive = 0, TriggerType = 3, TriggerMission = 5;

        private const int SwitchDisabledThisFrame = 24430 + 6;
        private const int CurrentCharacter = 114963 + 2370 + 539 + 4321;

        /// <summary>Triggers we turned off: mission and original type, by index.</summary>
        private static readonly Dictionary<int, KeyValuePair<int, int>> _disabled = new Dictionary<int, KeyValuePair<int, int>>();
        private static bool? _supported;

        [DllImport("ScriptHookV.dll", EntryPoint = "?getGlobalPtr@@YAPEA_KH@Z", ExactSpelling = true)]
        private static extern IntPtr GetGlobalPtr(int index);

        private static int Get(int index) { var p = (int*)GetGlobalPtr(index); return p == null ? int.MinValue : *p; }
        private static void Set(int index, int value) { var p = (int*)GetGlobalPtr(index); if (p != null) { *p = value; } }
        private static int Trigger(int i, int field) => Triggers + 1 + i * TriggerSize + field;

        /// <summary>Whether this is the game version we know, and its variables look the way they should.</summary>
        public static bool Supported
        {
            get
            {
                if (_supported == null)
                {
                    try
                    {
                        var version = Process.GetCurrentProcess().MainModule.FileVersionInfo.FileVersion;
                        // Arrays start with their length
                        var requests = Get(Requests);
                        var triggers = Get(Triggers);
                        _supported = version == SupportedVersion && requests == 8 && triggers == MaxTriggers && LooksRight();
                        Main.Logger.Info($"Story: game {version}, arrays {requests}/{triggers}, slot {Get(SlotType)}, supported: {_supported}");
                    }
                    catch (Exception ex)
                    {
                        _supported = false;
                        Main.Logger.Error("Story: could not access the game's scripts", ex);
                    }
                }
                return _supported.Value;
            }
        }

        private static bool LooksRight()
        {
            var count = Get(TriggerCount);
            var slot = Get(SlotType);
            return count >= 0 && count <= MaxTriggers && slot >= 0 && slot <= 20;
        }

        public static bool StoryMissionRunning
        {
            get
            {
                if (!Supported || Holding) { return false; }
                var type = Get(SlotType);
                return type == SlotStoryMission || type == SlotStoryMission2 || type == SlotStoryMission3;
            }
        }
        private static bool Holding => Get(SlotOwner) == OurToken;

        /// <summary>0-2 for the three main characters, otherwise the game doesn't recognize the player.</summary>
        public static bool CharacterRecognized => !Supported || (Get(CurrentCharacter) >= 0 && Get(CurrentCharacter) < 3);

        /// <summary>Turn off all waiting story missions. Call regularly, the game adds new ones.</summary>
        public static void DisableTriggers()
        {
            if (!Supported || !LooksRight()) { return; }
            for (int i = 0; i < Get(TriggerCount); i++)
            {
                var type = Get(Trigger(i, TriggerType));
                if (Get(Trigger(i, TriggerActive)) != 1 || !StoryRules.CanDisableTrigger(type)) { continue; }
                _disabled[i] = new KeyValuePair<int, int>(Get(Trigger(i, TriggerMission)), type);
                Set(Trigger(i, TriggerType), StoryRules.TriggerNever);
            }
        }

        public static void EnableTriggers()
        {
            if (_disabled.Count == 0) { return; }
            foreach (var d in _disabled)
            {
                // The game may have put another mission in that place
                if (Get(Trigger(d.Key, TriggerActive)) == 1 && Get(Trigger(d.Key, TriggerMission)) == d.Value.Key
                    && Get(Trigger(d.Key, TriggerType)) == StoryRules.TriggerNever)
                {
                    Set(Trigger(d.Key, TriggerType), d.Value.Value);
                }
            }
            _disabled.Clear();
        }

        /// <summary>Make the game believe that something is running, so it doesn't start missions.</summary>
        /// <param name="everything">Block shops and side activities too, as during a story mission</param>
        public static void HoldSlot(bool everything)
        {
            if (!Supported) { return; }
            var type = everything ? SlotStoryMission : SlotRandomEvent;
            if (Holding)
            {
                if (Get(SlotType) != type) { Set(SlotType, type); }
                return;
            }
            if (Get(SlotType) != SlotFree || Get(RequestCount) != 0) { return; }
            Set(SlotThread, 0);
            Set(SlotOwner, OurToken);
            Set(SlotType, type);
        }

        public static void ReleaseSlot()
        {
            if (_supported != true || !Holding) { return; }
            Set(RequestCount, 0);
            Set(SlotThread, 0);
            Set(SlotOwner, -1);
            Set(SlotType, SlotFree);
        }

        public static void DisableSwitchThisFrame()
        {
            if (Supported) { Set(SwitchDisabledThisFrame, 1); }
        }
    }
}
