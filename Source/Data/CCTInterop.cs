using System;
using System.Collections.Generic;
using MonoMod.ModInterop;

namespace Celeste.Mod.RoomLoopCCT.Data {
    /// <summary>
    /// Optional ModInterop bridge to ConsistencyTracker (viddie/ConsistencyTrackerMod).
    /// Matches ConsistencyTrackerAPI exported under [ModExportName("ConsistencyTracker")].
    /// </summary>
    [ModImportName("ConsistencyTracker")]
    public static class CCTInterop {
        public static Func<List<List<string>>> GetSimplifiedPath;
        public static Func<bool, List<string>> GetCheckpointNames;
        public static Func<string, List<bool>> GetRoomAttempts;

        public static bool IsAvailable => GetSimplifiedPath != null || GetRoomAttempts != null;

        public static void Initialize() {
            typeof(CCTInterop).ModInterop();
        }
    }
}
