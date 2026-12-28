using System;
using System.Collections.Generic;

namespace Celeste.Mod.RoomLoopCCT.Data {
    /// <summary>
    /// Tracks fresh practice statistics starting strictly from when a loop is set/switched/reset:
    /// - Per-room attempts, pass rate, death probability, current streak (+win/-loss), best streak, deaths, time
    /// - Overall loop attempts-per-clear history and full-loop streak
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
            if (Attempts.Count == 0) return -1f;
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
                HasStats = Attempts.Count > 0 || Deaths > 0 || Clears > 0 || TimeTicks > 0,
                Attempts = new List<bool>(Attempts),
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

        /// <summary>Attempts taken for each completed loop (for sparkline history).</summary>
        public List<int> AttemptsPerCompletedLoop { get; } = new();

        /// <summary>Rolling overall loop clear rate after each attempt (death=0, clear=1).</summary>
        public List<bool> OverallLoopAttempts { get; } = new();

        public string FormatTag => $"#{CurrentLoopNumber}-{CurrentAttemptNumber}";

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

        /// <summary>
        /// Marks the current loop #a as completed, increments a -> a+1 and resets b -> 1.
        /// Returns (completedLoopNumber, triesInThatLoop, newFullLoopStreak).
        /// </summary>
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
