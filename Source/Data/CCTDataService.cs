using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Celeste.Mod.RoomLoopCCT.Data {
    public enum DashboardScope {
        Auto,     // Range (if valid) -> Selected Segment (if any) -> All Rooms
        Range,    // Start..End range only
        Segment,  // CCT selected segment only
        All       // All chapter rooms (MapData + stats)
    }

    public class CheckpointRangeInfo {
        public string Name { get; set; }
        public string Abbreviation { get; set; }
        public string StartRoom { get; set; }
        public string EndRoom { get; set; }
        public int RoomCount { get; set; }
    }

    public class CCTSegmentSummary {
        public int Index { get; set; }
        public string Name { get; set; }
        public string StartRoom { get; set; }
        public string EndRoom { get; set; }
        public int RoomCount { get; set; }
        public List<RoomViewData> Rooms { get; set; } = new();
    }

    /// <summary>
    /// Reads Consistency Tracker data from disk JSON files and merges live ModInterop attempts when available.
    /// Keeps Selected Segment rooms strictly separated from All Chapter rooms,
    /// and exposes checkpoint & segment ranges for loop profiles.
    /// </summary>
    public class CCTDataService {
        private static readonly char[] InvalidFileChars = Path.GetInvalidFileNameChars();

        public string CurrentChapterUID { get; private set; }
        public string CurrentChapterSID { get; private set; }
        public AreaMode CurrentMode { get; private set; }
        public string ChapterDisplayName { get; private set; } = "";
        public string DataSourceLabel { get; private set; } = "No CCT Data";
        public bool HasAnyStatsFile { get; private set; }
        public bool HasPathFile { get; private set; }
        public bool HasSelectedSegment => SegmentRooms.Count > 0;
        public string SelectedSegmentName { get; private set; } = "";
        public int SelectedSegmentIndex { get; private set; }
        public int GoldenCollectedCount { get; private set; }
        public int TotalDeathsInSave { get; private set; }
        public long TotalTimeInSaveTicks { get; private set; }

        /// <summary>Rooms strictly belonging to the currently selected CCT path segment.</summary>
        public List<RoomViewData> SegmentRooms { get; private set; } = new();

        /// <summary>All known rooms in the chapter (segment rooms + MapData + stats file).</summary>
        public List<RoomViewData> AllChapterRooms { get; private set; } = new();

        /// <summary>Default ordered rooms: selected segment when available, otherwise all chapter rooms.</summary>
        public List<RoomViewData> OrderedRooms => HasSelectedSegment ? SegmentRooms : AllChapterRooms;

        /// <summary>Checkpoint ranges extracted from the selected CCT segment (or MapData fallback).</summary>
        public List<CheckpointRangeInfo> CheckpointRanges { get; private set; } = new();

        /// <summary>All segments found in the chapter's CCT paths file.</summary>
        public List<CCTSegmentSummary> AvailableSegments { get; private set; } = new();

        public Dictionary<string, RoomViewData> RoomLookup { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<CCTOldSession> SessionHistory { get; private set; } = new();

        private string statsFilePath;
        private string pathFilePath;
        private DateTime lastStatsWriteUtc = DateTime.MinValue;
        private DateTime lastPathWriteUtc = DateTime.MinValue;
        private float liveRefreshTimer;

        private string CctRoot => Path.Combine(Everest.PathGame, "ConsistencyTracker");
        private string StatsDir => Path.Combine(CctRoot, "stats");
        private string PathsDir => Path.Combine(CctRoot, "paths");

        public static string GetChapterUID(AreaKey area) {
            string sid = area.SID ?? AreaData.Get(area)?.SID ?? $"area_{area.ID}";
            return $"{sid}/{area.Mode}";
        }

        public static string SanitizeFilePart(string raw) {
            if (string.IsNullOrEmpty(raw)) return "unknown";
            char[] chars = raw.ToCharArray();
            for (int i = 0; i < chars.Length; i++) {
                char c = chars[i];
                if (c == '/' || c == '\\' || c == ':' || Array.IndexOf(InvalidFileChars, c) >= 0) {
                    chars[i] = '_';
                }
            }
            return new string(chars);
        }

        public void EnsureChapterLoaded(AreaKey area, MapData mapData = null, bool forceReload = false) {
            string uid = GetChapterUID(area);
            bool chapterChanged = !string.Equals(CurrentChapterUID, uid, StringComparison.OrdinalIgnoreCase);

            if (chapterChanged) {
                CurrentChapterUID = uid;
                CurrentChapterSID = area.SID ?? AreaData.Get(area)?.SID ?? $"area_{area.ID}";
                CurrentMode = area.Mode;
                ChapterDisplayName = $"{CurrentChapterSID} [{area.Mode}]";
                statsFilePath = FindCctFile(StatsDir, CurrentChapterSID, CurrentMode);
                pathFilePath = FindCctFile(PathsDir, CurrentChapterSID, CurrentMode);
                lastStatsWriteUtc = DateTime.MinValue;
                lastPathWriteUtc = DateTime.MinValue;
                forceReload = true;
            }

            bool statsChanged = FileChanged(statsFilePath, ref lastStatsWriteUtc);
            bool pathChanged = FileChanged(pathFilePath, ref lastPathWriteUtc);

            if (forceReload || statsChanged || pathChanged) {
                if (forceReload) {
                    if (statsFilePath == null || !File.Exists(statsFilePath))
                        statsFilePath = FindCctFile(StatsDir, CurrentChapterSID, CurrentMode);
                    if (pathFilePath == null || !File.Exists(pathFilePath))
                        pathFilePath = FindCctFile(PathsDir, CurrentChapterSID, CurrentMode);
                }

                ReloadFromDisk(area, mapData);
                if (!string.IsNullOrEmpty(statsFilePath) && File.Exists(statsFilePath))
                    lastStatsWriteUtc = File.GetLastWriteTimeUtc(statsFilePath);
                if (!string.IsNullOrEmpty(pathFilePath) && File.Exists(pathFilePath))
                    lastPathWriteUtc = File.GetLastWriteTimeUtc(pathFilePath);
            }
        }

        public void Update(float dt, AreaKey? activeArea, MapData mapData = null) {
            if (!activeArea.HasValue) return;
            liveRefreshTimer += dt;
            if (liveRefreshTimer >= 1.5f) {
                liveRefreshTimer = 0f;
                EnsureChapterLoaded(activeArea.Value, mapData, forceReload: false);
                MergeLiveInteropAttempts();
            }
        }

        public void ForceRefresh(AreaKey area, MapData mapData = null) {
            EnsureChapterLoaded(area, mapData, forceReload: true);
            MergeLiveInteropAttempts();
        }

        private static bool FileChanged(string path, ref DateTime lastWrite) {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try {
                DateTime current = File.GetLastWriteTimeUtc(path);
                return current != lastWrite;
            } catch {
                return false;
            }
        }

        private static string FindCctFile(string dir, string sid, AreaMode mode) {
            if (!Directory.Exists(dir)) return null;

            string sanitized = SanitizeFilePart(sid);
            string exactPath = Path.Combine(dir, $"{sanitized}_{mode}.json");
            if (File.Exists(exactPath)) return exactPath;

            string altPath = Path.Combine(dir, $"{sanitized.Replace('-', '_')}_{mode}.json");
            if (File.Exists(altPath)) return altPath;

            string suffix = $"_{mode}.json";
            try {
                foreach (string file in Directory.EnumerateFiles(dir, $"*{suffix}")) {
                    string name = Path.GetFileName(file);
                    if (name.EndsWith("_backup.json", StringComparison.OrdinalIgnoreCase)) continue;
                    string baseNoExt = name.Substring(0, name.Length - suffix.Length);
                    if (string.Equals(baseNoExt, sanitized, StringComparison.OrdinalIgnoreCase)) {
                        return file;
                    }
                }
            } catch {
                // Ignore directory scan errors
            }

            return null;
        }

        private void ReloadFromDisk(AreaKey area, MapData mapData) {
            CCTStatsFile statsFile = null;
            CCTPathsFile pathsFile = null;

            HasAnyStatsFile = false;
            HasPathFile = false;
            SelectedSegmentName = "";
            SelectedSegmentIndex = 0;

            if (!string.IsNullOrEmpty(statsFilePath) && File.Exists(statsFilePath)) {
                try {
                    string text = File.ReadAllText(statsFilePath);
                    statsFile = JsonConvert.DeserializeObject<CCTStatsFile>(text);
                    HasAnyStatsFile = statsFile?.SegmentStats != null && statsFile.SegmentStats.Count > 0;
                } catch (Exception ex) {
                    Logger.Log(LogLevel.Warn, "RoomLoopCCT", $"Failed to parse CCT stats file '{statsFilePath}': {ex.Message}");
                }
            }

            if (!string.IsNullOrEmpty(pathFilePath) && File.Exists(pathFilePath)) {
                try {
                    string text = File.ReadAllText(pathFilePath);
                    pathsFile = JsonConvert.DeserializeObject<CCTPathsFile>(text);
                    HasPathFile = pathsFile?.Segments != null && pathsFile.Segments.Count > 0;
                } catch (Exception ex) {
                    Logger.Log(LogLevel.Warn, "RoomLoopCCT", $"Failed to parse CCT path file '{pathFilePath}': {ex.Message}");
                }
            }

            int segIndex = 0;
            if (pathsFile != null && pathsFile.SelectedIndex >= 0 && pathsFile.SelectedIndex < pathsFile.Segments.Count) {
                segIndex = pathsFile.SelectedIndex;
            }
            SelectedSegmentIndex = segIndex;

            CCTChapterStats chapterStats = null;
            if (HasAnyStatsFile) {
                int sIdx = Math.Clamp(segIndex, 0, statsFile.SegmentStats.Count - 1);
                chapterStats = statsFile.SegmentStats[sIdx];
            }

            CCTPathInfo pathInfo = null;
            if (HasPathFile) {
                var segObj = pathsFile.Segments[segIndex];
                SelectedSegmentName = !string.IsNullOrWhiteSpace(segObj?.Name) ? segObj.Name : $"Segment {segIndex + 1}";
                pathInfo = segObj?.Path;
            }

            if (!string.IsNullOrEmpty(pathInfo?.ChapterDisplayName)) {
                ChapterDisplayName = pathInfo.ChapterDisplayName;
            } else if (!string.IsNullOrEmpty(chapterStats?.ChapterName)) {
                ChapterDisplayName = $"{chapterStats.ChapterName} [{chapterStats.SideName ?? area.Mode.ToString()}]";
            } else {
                ChapterDisplayName = $"{CurrentChapterSID} [{area.Mode}]";
            }

            GoldenCollectedCount = chapterStats?.GoldenCollectedCount ?? 0;
            TotalDeathsInSave = chapterStats?.GameData?.TotalDeaths ?? 0;
            TotalTimeInSaveTicks = chapterStats?.GameData?.TotalTime ?? 0;
            SessionHistory = chapterStats?.OldSessions ?? new List<CCTOldSession>();

            var segRooms = new List<RoomViewData>();
            var allRooms = new List<RoomViewData>();
            var lookup = new Dictionary<string, RoomViewData>(StringComparer.OrdinalIgnoreCase);

            RoomViewData AddRoom(List<RoomViewData> targetList, string roomName, string customName, string cpName, string cpAbbr, bool isNonGameplay, int diffWeight) {
                if (string.IsNullOrEmpty(roomName)) return null;
                if (lookup.TryGetValue(roomName, out var existing)) {
                    return existing;
                }

                var vm = new RoomViewData {
                    RoomName = roomName,
                    DisplayName = string.IsNullOrWhiteSpace(customName) ? roomName : customName,
                    CheckpointName = cpName ?? "",
                    CheckpointAbbrev = cpAbbr ?? "",
                    PathIndex = allRooms.Count,
                    IsNonGameplay = isNonGameplay,
                    DifficultyWeight = diffWeight
                };

                if (chapterStats?.Rooms != null && TryGetRoomStats(chapterStats.Rooms, roomName, out CCTRoomStats rs)) {
                    ApplyRoomStats(vm, rs);
                }

                lookup[roomName] = vm;
                allRooms.Add(vm);
                targetList?.Add(vm);
                return vm;
            }

            // 1. Strictly load rooms from the selected CCT segment path
            if (pathInfo?.Checkpoints != null) {
                foreach (var cp in pathInfo.Checkpoints) {
                    if (cp?.Rooms == null) continue;
                    foreach (var r in cp.Rooms) {
                        string rName = !string.IsNullOrEmpty(r?.DebugRoomName) ? r.DebugRoomName : r?.ActualDebugRoomName;
                        AddRoom(segRooms, rName, r?.CustomRoomName, cp.Name, cp.Abbreviation, r?.IsNonGameplayRoom ?? false, r?.DifficultyWeight ?? -1);
                    }
                }
            }

            // 2. Append extra rooms from MapData into AllChapterRooms ONLY (never pollute SegmentRooms)
            if (mapData?.Levels != null) {
                foreach (var lvl in mapData.Levels) {
                    if (!string.IsNullOrEmpty(lvl?.Name) && !lookup.ContainsKey(lvl.Name)) {
                        AddRoom(null, lvl.Name, null, "Map", "MAP", false, -1);
                    }
                }
            }

            // 3. Append any remaining rooms from CCT stats file into AllChapterRooms ONLY
            if (chapterStats?.Rooms != null) {
                foreach (var kv in chapterStats.Rooms) {
                    if (!lookup.ContainsKey(kv.Key)) {
                        AddRoom(null, kv.Key, null, "Stats", "ST", false, -1);
                    }
                }
            }

            // 4. Build all CCT segment summaries (so user can switch freely like CCT)
            var segSummaries = new List<CCTSegmentSummary>();
            if (pathsFile?.Segments != null) {
                for (int si = 0; si < pathsFile.Segments.Count; si++) {
                    var segObj = pathsFile.Segments[si];
                    var segRoomList = new List<RoomViewData>();
                    string firstGameplay = null;
                    string lastGameplay = null;
                    string firstAny = null;
                    string lastAny = null;

                    if (segObj?.Path?.Checkpoints != null) {
                        foreach (var cp in segObj.Path.Checkpoints) {
                            if (cp?.Rooms == null) continue;
                            foreach (var r in cp.Rooms) {
                                string rName = !string.IsNullOrEmpty(r?.DebugRoomName) ? r.DebugRoomName : r?.ActualDebugRoomName;
                                if (string.IsNullOrEmpty(rName)) continue;
                                firstAny ??= rName;
                                lastAny = rName;
                                if (!(r?.IsNonGameplayRoom ?? false)) {
                                    firstGameplay ??= rName;
                                    lastGameplay = rName;
                                }
                                if (lookup.TryGetValue(rName, out var existingVm)) {
                                    segRoomList.Add(existingVm);
                                } else {
                                    segRoomList.Add(AddRoom(null, rName, r?.CustomRoomName, cp.Name, cp.Abbreviation, r?.IsNonGameplayRoom ?? false, r?.DifficultyWeight ?? -1));
                                }
                            }
                        }
                    }

                    string sr = firstGameplay ?? firstAny;
                    string er = lastGameplay ?? lastAny;
                    if (!string.IsNullOrEmpty(sr) && !string.IsNullOrEmpty(er)) {
                        segSummaries.Add(new CCTSegmentSummary {
                            Index = si,
                            Name = !string.IsNullOrWhiteSpace(segObj?.Name) ? segObj.Name : $"Segment {si + 1}",
                            StartRoom = sr,
                            EndRoom = er,
                            RoomCount = segRoomList.Count,
                            Rooms = segRoomList
                        });
                    }
                }
            }
            AvailableSegments = segSummaries;

            // 5. Build Checkpoint loop ranges (prefer CCT path checkpoints; fall back to Celeste ModeProperties.Checkpoints)
            var cpRanges = new List<CheckpointRangeInfo>();
            if (pathInfo?.Checkpoints != null && pathInfo.Checkpoints.Count > 0) {
                for (int ci = 0; ci < pathInfo.Checkpoints.Count; ci++) {
                    var cp = pathInfo.Checkpoints[ci];
                    if (cp?.Rooms == null || cp.Rooms.Count == 0) continue;

                    string firstG = null, lastG = null, firstA = null, lastA = null;
                    int count = 0;
                    foreach (var r in cp.Rooms) {
                        string rName = !string.IsNullOrEmpty(r?.DebugRoomName) ? r.DebugRoomName : r?.ActualDebugRoomName;
                        if (string.IsNullOrEmpty(rName)) continue;
                        count++;
                        firstA ??= rName;
                        lastA = rName;
                        if (!(r?.IsNonGameplayRoom ?? false)) {
                            firstG ??= rName;
                            lastG = rName;
                        }
                    }

                    string sr = firstG ?? firstA;
                    string er = lastG ?? lastA;
                    if (!string.IsNullOrEmpty(sr) && !string.IsNullOrEmpty(er)) {
                        string cpLabel = !string.IsNullOrWhiteSpace(cp.Abbreviation)
                            ? cp.Abbreviation
                            : $"CP{ci + 1}";
                        cpRanges.Add(new CheckpointRangeInfo {
                            Name = !string.IsNullOrWhiteSpace(cp.Name) ? cp.Name : cpLabel,
                            Abbreviation = cpLabel,
                            StartRoom = sr,
                            EndRoom = er,
                            RoomCount = count
                        });
                    }
                }
            } else {
                // Fallback: extract checkpoints from Celeste AreaData
                try {
                    var modeProps = AreaData.Get(area)?.Mode[(int)area.Mode];
                    var cps = modeProps?.Checkpoints;
                    if (cps != null && cps.Length > 0 && mapData?.Levels != null && mapData.Levels.Count > 0) {
                        var levelNames = new List<string>();
                        foreach (var l in mapData.Levels) {
                            if (!string.IsNullOrEmpty(l?.Name)) levelNames.Add(l.Name);
                        }

                        var anchors = new List<(string Label, int Idx, string LevelName)>();
                        string startLvl = mapData.StartLevel()?.Name;
                        if (!string.IsNullOrEmpty(startLvl)) {
                            int sIdx = levelNames.FindIndex(n => string.Equals(n, startLvl, StringComparison.OrdinalIgnoreCase));
                            if (sIdx >= 0) anchors.Add(("START", sIdx, startLvl));
                        }
                        for (int i = 0; i < cps.Length; i++) {
                            string cpLvl = cps[i]?.Level;
                            if (string.IsNullOrEmpty(cpLvl)) continue;
                            int cIdx = levelNames.FindIndex(n => string.Equals(n, cpLvl, StringComparison.OrdinalIgnoreCase));
                            if (cIdx >= 0 && !anchors.Exists(a => string.Equals(a.LevelName, cpLvl, StringComparison.OrdinalIgnoreCase))) {
                                anchors.Add(($"CP{i + 1}", cIdx, cpLvl));
                            }
                        }

                        anchors.Sort((a, b) => a.Idx.CompareTo(b.Idx));
                        for (int i = 0; i < anchors.Count; i++) {
                            int startIdx = anchors[i].Idx;
                            int endIdx = (i + 1 < anchors.Count) ? Math.Max(startIdx, anchors[i + 1].Idx - 1) : levelNames.Count - 1;
                            cpRanges.Add(new CheckpointRangeInfo {
                                Name = anchors[i].Label,
                                Abbreviation = anchors[i].Label,
                                StartRoom = levelNames[startIdx],
                                EndRoom = levelNames[endIdx],
                                RoomCount = Math.Max(1, endIdx - startIdx + 1)
                            });
                        }
                    }
                } catch (Exception ex) {
                    Logger.Log(LogLevel.Warn, "RoomLoopCCT", $"Failed extracting MapData checkpoints: {ex.Message}");
                }
            }
            CheckpointRanges = cpRanges;

            SegmentRooms = segRooms;
            AllChapterRooms = allRooms;
            RoomLookup = lookup;

            if (CCTInterop.IsAvailable && HasAnyStatsFile) {
                DataSourceLabel = "CCT Live + File";
            } else if (CCTInterop.IsAvailable) {
                DataSourceLabel = "CCT Live";
            } else if (HasAnyStatsFile) {
                DataSourceLabel = "CCT File";
            } else {
                DataSourceLabel = "No CCT Data";
            }
        }

        private static bool TryGetRoomStats(Dictionary<string, CCTRoomStats> rooms, string roomName, out CCTRoomStats rs) {
            if (rooms.TryGetValue(roomName, out rs)) return true;
            foreach (var kv in rooms) {
                if (string.Equals(kv.Key, roomName, StringComparison.OrdinalIgnoreCase)) {
                    rs = kv.Value;
                    return true;
                }
            }
            rs = null;
            return false;
        }

        private static void ApplyRoomStats(RoomViewData vm, CCTRoomStats rs) {
            if (rs == null) return;
            vm.HasStats = true;
            vm.Attempts = rs.PreviousAttempts != null ? new List<bool>(rs.PreviousAttempts) : new List<bool>();
            vm.LastFiveRate = rs.LastFiveRate;
            vm.LastTenRate = rs.LastTenRate;
            vm.LastTwentyRate = rs.LastTwentyRate;
            vm.AllRate = vm.Attempts.Count > 0 ? RoomViewData.ComputeLastN(vm.Attempts, vm.Attempts.Count) : rs.LastTwentyRate;
            vm.MaxRate = rs.MaxRate;
            vm.SuccessStreak = rs.SuccessStreak;
            vm.SuccessStreakBest = rs.SuccessStreakBest;
            vm.GoldenDeaths = rs.GoldenBerryDeaths;
            vm.GoldenDeathsSession = rs.GoldenBerryDeathsSession;
            vm.DeathsInCurrentRun = rs.DeathsInCurrentRun;
            vm.TimeSpentTicks = rs.TimeSpentInRoom;
            vm.FirstPlayTicks = rs.TimeSpentInRoomFirstPlaythrough;
        }

        public void MergeLiveInteropAttempts() {
            if (CCTInterop.GetRoomAttempts == null) return;
            bool anyMerged = false;

            // Shared instances across SegmentRooms and AllChapterRooms
            foreach (var vm in AllChapterRooms) {
                try {
                    List<bool> live = CCTInterop.GetRoomAttempts(vm.RoomName);
                    if (live != null && live.Count > 0) {
                        vm.Attempts = new List<bool>(live);
                        vm.HasStats = true;
                        vm.LastFiveRate = RoomViewData.ComputeLastN(vm.Attempts, 5);
                        vm.LastTenRate = RoomViewData.ComputeLastN(vm.Attempts, 10);
                        vm.LastTwentyRate = RoomViewData.ComputeLastN(vm.Attempts, 20);
                        vm.AllRate = RoomViewData.ComputeLastN(vm.Attempts, vm.Attempts.Count);
                        anyMerged = true;
                    }
                } catch {
                    break;
                }
            }

            if (anyMerged) {
                DataSourceLabel = HasAnyStatsFile ? "CCT Live + File" : "CCT Live";
            }
        }

        public bool TryGetRoom(string roomName, out RoomViewData data) {
            if (string.IsNullOrEmpty(roomName)) {
                data = null;
                return false;
            }
            return RoomLookup.TryGetValue(roomName, out data);
        }

        /// <summary>
        /// Tries to slice [startRoom..endRoom] from SegmentRooms first, then AllChapterRooms.
        /// If no valid range is available, returns SegmentRooms (if defined) else AllChapterRooms.
        /// </summary>
        public List<RoomViewData> GetRoomsForRange(string startRoom, string endRoom, out int startIdx, out int endIdx) {
            if (TrySlice(SegmentRooms, startRoom, endRoom, out var segSlice, out startIdx, out endIdx)) {
                return segSlice;
            }
            if (TrySlice(AllChapterRooms, startRoom, endRoom, out var allSlice, out startIdx, out endIdx)) {
                return allSlice;
            }
            startIdx = -1;
            endIdx = -1;
            return HasSelectedSegment ? SegmentRooms : AllChapterRooms;
        }

        public List<RoomViewData> GetRoomsForScope(DashboardScope requestedScope, string startRoom, string endRoom, out string effectiveLabel, out bool isRange, out int startIdx, out int endIdx) {
            startIdx = -1;
            endIdx = -1;
            isRange = false;

            if (requestedScope == DashboardScope.All) {
                effectiveLabel = $"ALL ({AllChapterRooms.Count})";
                return AllChapterRooms;
            }

            if (requestedScope == DashboardScope.Segment) {
                if (HasSelectedSegment) {
                    effectiveLabel = $"SEG: {SelectedSegmentName}";
                    return SegmentRooms;
                }
                effectiveLabel = $"ALL ({AllChapterRooms.Count})";
                return AllChapterRooms;
            }

            // Range or Auto: check if start/end range is valid
            if (TrySlice(SegmentRooms, startRoom, endRoom, out var segRange, out startIdx, out endIdx)
                || TrySlice(AllChapterRooms, startRoom, endRoom, out segRange, out startIdx, out endIdx)) {
                isRange = true;
                effectiveLabel = $"RANGE ({segRange.Count})";
                return segRange;
            }

            // Fallback: selected segment if defined, otherwise all chapter rooms
            if (HasSelectedSegment) {
                effectiveLabel = $"SEG: {SelectedSegmentName}";
                return SegmentRooms;
            }

            effectiveLabel = $"ALL ({AllChapterRooms.Count})";
            return AllChapterRooms;
        }

        private static bool TrySlice(List<RoomViewData> source, string startRoom, string endRoom, out List<RoomViewData> slice, out int startIdx, out int endIdx) {
            slice = null;
            startIdx = -1;
            endIdx = -1;
            if (source == null || source.Count == 0 || string.IsNullOrEmpty(startRoom) || string.IsNullOrEmpty(endRoom)) {
                return false;
            }

            for (int i = 0; i < source.Count; i++) {
                if (string.Equals(source[i].RoomName, startRoom, StringComparison.OrdinalIgnoreCase)) startIdx = i;
                if (string.Equals(source[i].RoomName, endRoom, StringComparison.OrdinalIgnoreCase)) endIdx = i;
            }

            if (startIdx >= 0 && endIdx >= 0) {
                int lo = Math.Min(startIdx, endIdx);
                int hi = Math.Max(startIdx, endIdx);
                slice = source.GetRange(lo, hi - lo + 1);
                return true;
            }

            return false;
        }

        public static RangeSummary ComputeSummary(List<RoomViewData> rooms, RateWindow window) {
            var summary = new RangeSummary { TotalRooms = rooms?.Count ?? 0 };
            if (rooms == null || rooms.Count == 0) return summary;

            double product = 1.0;
            double sum = 0.0;
            int ratedCount = 0;
            float minRate = float.MaxValue;
            RoomViewData weakest = null;

            foreach (var r in rooms) {
                summary.TotalGoldenDeaths += r.GoldenDeaths;
                summary.TotalTimeTicks += r.TimeSpentTicks;
                summary.BestStreakSum += r.SuccessStreakBest;

                if (!r.HasStats || r.IsNonGameplay) continue;
                float rate = r.GetRate(window);
                if (rate < 0f) continue;

                summary.RoomsWithData++;
                ratedCount++;
                sum += rate;
                product *= Math.Clamp(rate, 0f, 1f);

                if (rate < minRate) {
                    minRate = rate;
                    weakest = r;
                }
            }

            if (ratedCount > 0) {
                summary.AverageRate = (float)(sum / ratedCount);
                summary.ClearChance = (float)product;
                summary.WeakestRoom = weakest;
                summary.WeakestRate = minRate;
            }

            return summary;
        }

        public static string FormatTicks(long ticks, TimeDisplayFormat format = TimeDisplayFormat.Auto) {
            if (format == TimeDisplayFormat.Hidden) return "";
            if (ticks <= 0) return format == TimeDisplayFormat.MinutesSeconds ? "0:00" : "0s";
            TimeSpan ts = TimeSpan.FromTicks(ticks);
            return format switch {
                TimeDisplayFormat.Seconds => $"{ts.TotalSeconds:0.0}s",
                TimeDisplayFormat.MinutesSeconds => $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}",
                TimeDisplayFormat.HoursMinutesSeconds => $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}",
                _ => ts.TotalHours >= 1
                    ? $"{(int)ts.TotalHours}h{ts.Minutes:D2}m"
                    : (ts.TotalMinutes >= 1 ? $"{(int)ts.TotalMinutes}m{ts.Seconds:D2}s" : $"{ts.TotalSeconds:0.0}s")
            };
        }

        public static string FormatSeconds(float seconds, TimeDisplayFormat format) {
            if (format == TimeDisplayFormat.Hidden) return "";
            if (seconds < 0f) seconds = 0f;
            TimeSpan ts = TimeSpan.FromSeconds(seconds);
            return format switch {
                TimeDisplayFormat.Seconds => $"{seconds:0.0}s",
                TimeDisplayFormat.MinutesSeconds => $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}.{ts.Milliseconds / 100}",
                TimeDisplayFormat.HoursMinutesSeconds => $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}",
                _ => ts.TotalHours >= 1
                    ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
                    : (ts.TotalMinutes >= 1 ? $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}.{ts.Milliseconds / 100}" : $"{seconds:0.0}s")
            };
        }

        public static string FormatRate(float rate) {
            if (rate < 0f) return "--";
            return $"{rate * 100f:0.0}%";
        }
    }
}
