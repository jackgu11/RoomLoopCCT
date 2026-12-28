using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Celeste.Mod.RoomLoopCCT.Data {
    /// <summary>
    /// Tracks practice statistics for a loop:
    /// - Per-room attempts, pass rate, current streak (+win/-loss), best streak, deaths, time
    /// - Overall loop attempts-per-clear history and full-loop streak
    /// - Supports cross-session JSON persistence for non-custom profiles (CP / CCT / Saved segments)
    /// </summary>
    public class LoopRoomRecord {
        public string RoomName { get; set; }
        public List<bool> Attempts { get; set; } = new();
        public int Clears { get; set; }
        public int Deaths { get; set; }
        public int CurrentStreak { get; set; } // +N clear streak, -N death streak
        public int BestStreak { get; set; }
        public long TimeTicks { get; set; }

        public float GetRate(RateWindow window) {
            if (Attempts == null || Attempts.Count == 0) return -1f;
            return window switch {
                RateWindow.Last5 => RoomViewData.ComputeLastN(Attempts, 5),
                RateWindow.Last10 => RoomViewData.ComputeLastN(Attempts, 10),
                RateWindow.Last20 => RoomViewData.ComputeLastN(Attempts, 20),
                _ => RoomViewData.ComputeLastN(Attempts, Attempts.Count)
            };
        }

        public RoomViewData ToViewData(int index, string checkpointLabel = "LOOP") {
            return new RoomViewData {
                RoomName = RoomName,
                DisplayName = RoomName,
                CheckpointName = checkpointLabel,
                CheckpointAbbrev = "LP",
                PathIndex = index,
                HasStats = (Attempts?.Count ?? 0) > 0 || Deaths > 0 || Clears > 0 || TimeTicks > 0,
                Attempts = Attempts != null ? new List<bool>(Attempts) : new List<bool>(),
                LastFiveRate = GetRate(RateWindow.Last5),
                LastTenRate = GetRate(RateWindow.Last10),
                LastTwentyRate = GetRate(RateWindow.Last20),
                AllRate = GetRate(RateWindow.All),
                SuccessStreak = CurrentStreak,
                SuccessStreakBest = BestStreak,
                GoldenDeaths = Deaths,
                TimeSpentTicks = TimeTicks
            };
        }
    }

    public class LoopSessionSnapshot {
        public string ChapterUID { get; set; }
        public string ProfileId { get; set; }
        public string ProfileLabel { get; set; }
        public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;

        public int CurrentLoopNumber { get; set; } = 1;
        public int CurrentAttemptNumber { get; set; } = 1;
        public int CompletedLoops { get; set; }
        public int TotalDeaths { get; set; }
        public int FullLoopStreak { get; set; }
        public int BestFullLoopStreak { get; set; }
        public float LastLoopSeconds { get; set; }
        public float BestLoopSeconds { get; set; } = -1f;

        public List<int> AttemptsPerCompletedLoop { get; set; } = new();
        public List<bool> OverallLoopAttempts { get; set; } = new();
        public Dictionary<string, LoopRoomRecord> Rooms { get; set; } = new();
    }

    public class LoopSessionTracker {
        public Dictionary<string, LoopRoomRecord> Rooms { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>a in "#a-b": current loop number (starts at 1).</summary>
        public int CurrentLoopNumber { get; private set; } = 1;

        /// <summary>b in "#a-b": current attempt number within this loop (starts at 1).</summary>
        public int CurrentAttemptNumber { get; private set; } = 1;

        public int CompletedLoops { get; private set; }
        public int TotalDeaths { get; private set; }
        public int FullLoopStreak { get; private set; }
        public int BestFullLoopStreak { get; private set; }

        /// <summary>Attempts taken for each completed loop (for deaths-per-loop bar chart).</summary>
        public List<int> AttemptsPerCompletedLoop { get; } = new();

        /// <summary>Rolling overall loop clear rate after each attempt (death=0, clear=1).</summary>
        public List<bool> OverallLoopAttempts { get; } = new();

        public string FormatTag => $"#{CurrentLoopNumber}-{CurrentAttemptNumber}";
        public bool HasAnyData => CompletedLoops > 0 || TotalDeaths > 0 || Rooms.Count > 0;

        public static string HistoryDir => Path.Combine(Everest.PathGame, "RoomLoopCCT", "history");

        public static string GetHistoryFilePath(string chapterUID, string profileId) {
            string ch = CCTDataService.SanitizeFilePart(chapterUID);
            string pid = CCTDataService.SanitizeFilePart(profileId);
            return Path.Combine(HistoryDir, $"{ch}__{pid}.json");
        }

        public void Reset() {
            Rooms.Clear();
            CurrentLoopNumber = 1;
            CurrentAttemptNumber = 1;
            CompletedLoops = 0;
            TotalDeaths = 0;
            FullLoopStreak = 0;
            BestFullLoopStreak = 0;
            AttemptsPerCompletedLoop.Clear();
            OverallLoopAttempts.Clear();
        }

        public LoopSessionSnapshot ExportSnapshot(string chapterUID, string profileId, string profileLabel, float lastLoopSeconds, float bestLoopSeconds) {
            var roomsCopy = new Dictionary<string, LoopRoomRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in Rooms) {
                roomsCopy[kv.Key] = kv.Value;
            }
            return new LoopSessionSnapshot {
                ChapterUID = chapterUID,
                ProfileId = profileId,
                ProfileLabel = profileLabel,
                LastUpdatedUtc = DateTime.UtcNow,
                CurrentLoopNumber = CurrentLoopNumber,
                CurrentAttemptNumber = CurrentAttemptNumber,
                CompletedLoops = CompletedLoops,
                TotalDeaths = TotalDeaths,
                FullLoopStreak = FullLoopStreak,
                BestFullLoopStreak = BestFullLoopStreak,
                LastLoopSeconds = lastLoopSeconds,
                BestLoopSeconds = bestLoopSeconds,
                AttemptsPerCompletedLoop = new List<int>(AttemptsPerCompletedLoop),
                OverallLoopAttempts = new List<bool>(OverallLoopAttempts),
                Rooms = roomsCopy
            };
        }

        public void ImportSnapshot(LoopSessionSnapshot snap) {
            Reset();
            if (snap == null) return;

            CurrentLoopNumber = Math.Max(1, snap.CurrentLoopNumber);
            CurrentAttemptNumber = Math.Max(1, snap.CurrentAttemptNumber);
            CompletedLoops = Math.Max(0, snap.CompletedLoops);
            TotalDeaths = Math.Max(0, snap.TotalDeaths);
            FullLoopStreak = Math.Max(0, snap.FullLoopStreak);
            BestFullLoopStreak = Math.Max(0, snap.BestFullLoopStreak);

            if (snap.AttemptsPerCompletedLoop != null) {
                AttemptsPerCompletedLoop.AddRange(snap.AttemptsPerCompletedLoop);
            }
            if (snap.OverallLoopAttempts != null) {
                OverallLoopAttempts.AddRange(snap.OverallLoopAttempts);
            }
            if (snap.Rooms != null) {
                foreach (var kv in snap.Rooms) {
                    if (kv.Value == null) continue;
                    kv.Value.RoomName ??= kv.Key;
                    kv.Value.Attempts ??= new List<bool>();
                    Rooms[kv.Key] = kv.Value;
                }
            }
        }

        public void SaveToDisk(string chapterUID, string profileId, string profileLabel, float lastLoopSeconds, float bestLoopSeconds) {
            if (string.IsNullOrEmpty(chapterUID) || string.IsNullOrEmpty(profileId)) return;
            try {
                Directory.CreateDirectory(HistoryDir);
                string path = GetHistoryFilePath(chapterUID, profileId);
                var snap = ExportSnapshot(chapterUID, profileId, profileLabel, lastLoopSeconds, bestLoopSeconds);
                string json = JsonConvert.SerializeObject(snap, Formatting.Indented);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, path, overwrite: true);
            } catch (Exception ex) {
                Logger.Log(LogLevel.Warn, "RoomLoopCCT", $"Failed to save loop history ({chapterUID}/{profileId}): {ex.Message}");
            }
        }

        public bool TryLoadFromDisk(string chapterUID, string profileId, out LoopSessionSnapshot snap) {
            snap = null;
            if (string.IsNullOrEmpty(chapterUID) || string.IsNullOrEmpty(profileId)) return false;
            try {
                string path = GetHistoryFilePath(chapterUID, profileId);
                if (!File.Exists(path)) return false;
                string json = File.ReadAllText(path);
                snap = JsonConvert.DeserializeObject<LoopSessionSnapshot>(json);
                if (snap == null) return false;
                ImportSnapshot(snap);
                return true;
            } catch (Exception ex) {
                Logger.Log(LogLevel.Warn, "RoomLoopCCT", $"Failed to load loop history ({chapterUID}/{profileId}): {ex.Message}");
                return false;
            }
        }

        public static void DeleteFromDisk(string chapterUID, string profileId) {
            if (string.IsNullOrEmpty(chapterUID) || string.IsNullOrEmpty(profileId)) return;
            try {
                string path = GetHistoryFilePath(chapterUID, profileId);
                if (File.Exists(path)) File.Delete(path);
            } catch {
                // Ignore delete error
            }
        }

        private LoopRoomRecord GetOrCreate(string roomName) {
            if (!Rooms.TryGetValue(roomName, out var rec)) {
                rec = new LoopRoomRecord { RoomName = roomName };
                Rooms[roomName] = rec;
            }
            return rec;
        }

        public void AddRoomTime(string roomName, float deltaSeconds) {
            if (string.IsNullOrEmpty(roomName) || deltaSeconds <= 0f) return;
            var rec = GetOrCreate(roomName);
            rec.TimeTicks += (long)(deltaSeconds * TimeSpan.TicksPerSecond);
        }

        public void RecordRoomClear(string roomName) {
            if (string.IsNullOrEmpty(roomName)) return;
            var rec = GetOrCreate(roomName);
            rec.Clears++;
            rec.Attempts.Add(true);
            rec.CurrentStreak = rec.CurrentStreak >= 0 ? rec.CurrentStreak + 1 : 1;
            if (rec.CurrentStreak > rec.BestStreak) rec.BestStreak = rec.CurrentStreak;
        }

        public void RecordDeath(string roomName) {
            TotalDeaths++;
            CurrentAttemptNumber++;
            FullLoopStreak = 0;
            OverallLoopAttempts.Add(false);

            if (!string.IsNullOrEmpty(roomName)) {
                var rec = GetOrCreate(roomName);
                rec.Deaths++;
                rec.Attempts.Add(false);
                rec.CurrentStreak = rec.CurrentStreak <= 0 ? rec.CurrentStreak - 1 : -1;
            }
        }

        public (int CompletedLoopNum, int TriesTaken, int Streak) RecordLoopComplete() {
            int doneNum = CurrentLoopNumber;
            int tries = CurrentAttemptNumber;
            CompletedLoops++;
            AttemptsPerCompletedLoop.Add(tries);
            OverallLoopAttempts.Add(true);

            FullLoopStreak++;
            if (FullLoopStreak > BestFullLoopStreak) BestFullLoopStreak = FullLoopStreak;

            CurrentLoopNumber++;
            CurrentAttemptNumber = 1;
            return (doneNum, tries, FullLoopStreak);
        }

        public List<RoomViewData> BuildViewRooms(List<string> orderedRoomNames) {
            var list = new List<RoomViewData>();
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (orderedRoomNames != null) {
                foreach (var name in orderedRoomNames) {
                    if (string.IsNullOrEmpty(name) || !added.Add(name)) continue;
                    var rec = Rooms.TryGetValue(name, out var existing) ? existing : new LoopRoomRecord { RoomName = name };
                    list.Add(rec.ToViewData(list.Count));
                }
            }

            foreach (var kv in Rooms) {
                if (added.Add(kv.Key)) {
                    list.Add(kv.Value.ToViewData(list.Count));
                }
            }
            return list;
        }

        public bool TryGetRoomView(string roomName, out RoomViewData view) {
            if (!string.IsNullOrEmpty(roomName) && Rooms.TryGetValue(roomName, out var rec)) {
                view = rec.ToViewData(0);
                return true;
            }
            view = null;
            return false;
        }

        public float OverallPassRate {
            get {
                int total = CompletedLoops + TotalDeaths;
                if (total <= 0) return -1f;
                return (float)CompletedLoops / total;
            }
        }

        public float OverallDeathProbability {
            get {
                int total = CompletedLoops + TotalDeaths;
                if (total <= 0) return -1f;
                return (float)TotalDeaths / total;
            }
        }
    }
}
