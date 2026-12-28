using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Celeste.Mod.RoomLoopCCT.Data {
    /// <summary>
    /// Safe float converter: CCT JSON occasionally serializes float.NaN / Infinity as strings ("NaN").
    /// </summary>
    public class SafeFloatConverter : JsonConverter<float> {
        public override float ReadJson(JsonReader reader, Type objectType, float existingValue, bool hasExistingValue, JsonSerializer serializer) {
            if (reader.TokenType == JsonToken.Null) return 0f;
            if (reader.TokenType == JsonToken.Float || reader.TokenType == JsonToken.Integer) {
                double d = Convert.ToDouble(reader.Value);
                return double.IsNaN(d) || double.IsInfinity(d) ? 0f : (float)d;
            }
            if (reader.TokenType == JsonToken.String) {
                string s = (reader.Value as string)?.Trim();
                if (float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsed)) {
                    return float.IsNaN(parsed) || float.IsInfinity(parsed) ? 0f : parsed;
                }
                return 0f;
            }
            return 0f;
        }

        public override void WriteJson(JsonWriter writer, float value, JsonSerializer serializer) {
            writer.WriteValue(float.IsNaN(value) || float.IsInfinity(value) ? 0f : value);
        }
    }

    // ---------- Stats JSON schema (ConsistencyTracker/stats/*.json) ----------

    public class CCTStatsFile {
        [JsonProperty("segmentStats")]
        public List<CCTChapterStats> SegmentStats { get; set; } = new();
    }

    public class CCTChapterStats {
        [JsonProperty("campaignName")]
        public string CampaignName { get; set; }

        [JsonProperty("chapterName")]
        public string ChapterName { get; set; }

        [JsonProperty("chapterSID")]
        public string ChapterSID { get; set; }

        [JsonProperty("chapterSIDDialogSanitized")]
        public string ChapterSIDDialogSanitized { get; set; }

        [JsonProperty("chapterUID")]
        public string ChapterUID { get; set; }

        [JsonProperty("sideName")]
        public string SideName { get; set; }

        [JsonProperty("goldenCollectedCount")]
        public int GoldenCollectedCount { get; set; }

        [JsonProperty("goldenCollectedCountSession")]
        public int GoldenCollectedCountSession { get; set; }

        [JsonProperty("sessionStarted")]
        public DateTime? SessionStarted { get; set; }

        [JsonProperty("rooms")]
        public Dictionary<string, CCTRoomStats> Rooms { get; set; } = new();

        [JsonProperty("oldSessions")]
        public List<CCTOldSession> OldSessions { get; set; } = new();

        [JsonProperty("gameData")]
        public CCTGameData GameData { get; set; }
    }

    public class CCTRoomStats {
        [JsonProperty("debugRoomName")]
        public string DebugRoomName { get; set; }

        [JsonProperty("goldenBerryDeaths")]
        public int GoldenBerryDeaths { get; set; }

        [JsonProperty("goldenBerryDeathsSession")]
        public int GoldenBerryDeathsSession { get; set; }

        [JsonProperty("previousAttempts")]
        public List<bool> PreviousAttempts { get; set; } = new();

        [JsonProperty("lastFiveRate")]
        [JsonConverter(typeof(SafeFloatConverter))]
        public float LastFiveRate { get; set; }

        [JsonProperty("lastTenRate")]
        [JsonConverter(typeof(SafeFloatConverter))]
        public float LastTenRate { get; set; }

        [JsonProperty("lastTwentyRate")]
        [JsonConverter(typeof(SafeFloatConverter))]
        public float LastTwentyRate { get; set; }

        [JsonProperty("maxRate")]
        [JsonConverter(typeof(SafeFloatConverter))]
        public float MaxRate { get; set; }

        [JsonProperty("successStreak")]
        public int SuccessStreak { get; set; }

        [JsonProperty("successStreakBest")]
        public int SuccessStreakBest { get; set; }

        [JsonProperty("deathsInCurrentRun")]
        public int DeathsInCurrentRun { get; set; }

        [JsonProperty("timeSpentInRoom")]
        public long TimeSpentInRoom { get; set; }

        [JsonProperty("timeSpentInRoomFirstPlaythrough")]
        public long TimeSpentInRoomFirstPlaythrough { get; set; }

        [JsonProperty("timeSpentInRoomInRuns")]
        public long TimeSpentInRoomInRuns { get; set; }
    }

    public class CCTOldSession {
        [JsonProperty("sessionStarted")]
        public DateTime? SessionStarted { get; set; }

        [JsonProperty("totalGoldenDeaths")]
        public int TotalGoldenDeaths { get; set; }

        [JsonProperty("totalSuccessRate")]
        [JsonConverter(typeof(SafeFloatConverter))]
        public float TotalSuccessRate { get; set; }

        [JsonProperty("pbRoomName")]
        public string PbRoomName { get; set; }

        [JsonProperty("averageRunDistance")]
        [JsonConverter(typeof(SafeFloatConverter))]
        public float AverageRunDistance { get; set; }

        [JsonProperty("averageRunDistanceSession")]
        [JsonConverter(typeof(SafeFloatConverter))]
        public float AverageRunDistanceSession { get; set; }

        [JsonProperty("totalGoldenCollections")]
        public int TotalGoldenCollections { get; set; }
    }

    public class CCTGameData {
        [JsonProperty("completed")]
        public bool Completed { get; set; }

        [JsonProperty("fullClear")]
        public bool FullClear { get; set; }

        [JsonProperty("totalTime")]
        public long TotalTime { get; set; }

        [JsonProperty("totalDeaths")]
        public int TotalDeaths { get; set; }
    }

    // ---------- Paths JSON schema (ConsistencyTracker/paths/*.json) ----------

    public class CCTPathsFile {
        [JsonProperty("selectedIndex")]
        public int SelectedIndex { get; set; }

        [JsonProperty("segments")]
        public List<CCTPathSegment> Segments { get; set; } = new();
    }

    public class CCTPathSegment {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("path")]
        public CCTPathInfo Path { get; set; }
    }

    public class CCTPathInfo {
        [JsonProperty("chapterDisplayName")]
        public string ChapterDisplayName { get; set; }

        [JsonProperty("chapterSID")]
        public string ChapterSID { get; set; }

        [JsonProperty("chapterUID")]
        public string ChapterUID { get; set; }

        [JsonProperty("checkpoints")]
        public List<CCTCheckpointInfo> Checkpoints { get; set; } = new();

        [JsonProperty("roomCount")]
        public int RoomCount { get; set; }

        [JsonProperty("gameplayRoomCount")]
        public int GameplayRoomCount { get; set; }
    }

    public class CCTCheckpointInfo {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("abbreviation")]
        public string Abbreviation { get; set; }

        [JsonProperty("rooms")]
        public List<CCTPathRoom> Rooms { get; set; } = new();
    }

    public class CCTPathRoom {
        [JsonProperty("ActualDebugRoomName")]
        public string ActualDebugRoomName { get; set; }

        [JsonProperty("debugRoomName")]
        public string DebugRoomName { get; set; }

        [JsonProperty("groupedRooms")]
        public List<string> GroupedRooms { get; set; } = new();

        [JsonProperty("customRoomName")]
        public string CustomRoomName { get; set; }

        [JsonProperty("isNonGameplayRoom")]
        public bool IsNonGameplayRoom { get; set; }

        [JsonProperty("difficultyWeight")]
        public int DifficultyWeight { get; set; }
    }

    // ---------- Unified View Model for UI & Debug Map ----------

    public class RoomViewData {
        public string RoomName { get; set; }
        public string DisplayName { get; set; }
        public string CheckpointName { get; set; }
        public string CheckpointAbbrev { get; set; }
        public int PathIndex { get; set; }
        public bool HasStats { get; set; }
        public bool IsNonGameplay { get; set; }
        public int DifficultyWeight { get; set; } = -1;

        public List<bool> Attempts { get; set; } = new();
        public float LastFiveRate { get; set; }
        public float LastTenRate { get; set; }
        public float LastTwentyRate { get; set; }
        public float AllRate { get; set; }
        public float MaxRate { get; set; }

        public int SuccessStreak { get; set; }
        public int SuccessStreakBest { get; set; }
        public int GoldenDeaths { get; set; }
        public int GoldenDeathsSession { get; set; }
        public int DeathsInCurrentRun { get; set; }
        public long TimeSpentTicks { get; set; }
        public long FirstPlayTicks { get; set; }

        public float GetRate(RateWindow window) {
            if (!HasStats) return -1f;
            if (Attempts == null || Attempts.Count == 0) {
                return window switch {
                    RateWindow.Last5 => LastFiveRate,
                    RateWindow.Last10 => LastTenRate,
                    RateWindow.Last20 => LastTwentyRate,
                    _ => AllRate
                };
            }
            return window switch {
                RateWindow.Last5 => ComputeLastN(Attempts, 5),
                RateWindow.Last10 => ComputeLastN(Attempts, 10),
                RateWindow.Last20 => ComputeLastN(Attempts, 20),
                _ => ComputeLastN(Attempts, Attempts.Count)
            };
        }

        public static float ComputeLastN(List<bool> attempts, int n) {
            if (attempts == null || attempts.Count == 0 || n <= 0) return -1f;
            int start = Math.Max(0, attempts.Count - n);
            int total = attempts.Count - start;
            int ok = 0;
            for (int i = start; i < attempts.Count; i++) {
                if (attempts[i]) ok++;
            }
            return total > 0 ? (float)ok / total : -1f;
        }
    }

    public class RangeSummary {
        public int TotalRooms { get; set; }
        public int RoomsWithData { get; set; }
        public float ClearChance { get; set; } = -1f;
        public float AverageRate { get; set; } = -1f;
        public RoomViewData WeakestRoom { get; set; }
        public float WeakestRate { get; set; } = -1f;
        public int TotalGoldenDeaths { get; set; }
        public long TotalTimeTicks { get; set; }
        public int BestStreakSum { get; set; }
    }

    public enum RateWindow {
        Last5,
        Last10,
        Last20,
        All
    }
}
