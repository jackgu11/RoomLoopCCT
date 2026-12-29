using System;
using System.Collections.Generic;
using System.Reflection;
using Celeste.Editor;
using Celeste.Mod.RoomLoopCCT.Data;
using Celeste.Mod.RoomLoopCCT.UI;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.RoomLoopCCT.Features {
    public class LoopProfile {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Kind { get; set; } // "CUSTOM", "CP", "CCT", "SAVED"
        public string StartRoom { get; set; }
        public string EndRoom { get; set; }
        public int RoomCount { get; set; }

        public bool IsValid => !string.IsNullOrEmpty(StartRoom) && !string.IsNullOrEmpty(EndRoom);
    }

    /// <summary>
    /// Manages:
    /// - Persistent Custom loop + Checkpoint / CCT Segment / Saved named segment profiles
    /// - Single-button Start/End picker
    /// - Auto-teleport to StartRoom when a loop is set/switched
    /// - Fresh LoopSessionTracker (#a-b counter, live streak, death probability, room attempts)
    /// - Streak milestone sound effects using built-in Celeste FMOD events
    /// - Re-entrancy-safe auto-teleport (End -> Start)
    /// </summary>
    public class LoopManager {
        private static readonly FieldInfo LevelTransitionField =
            typeof(Level).GetField("transition", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo PlayerTriggersInsideField =
            typeof(Player).GetField("triggersInside", BindingFlags.Instance | BindingFlags.NonPublic);

        private RoomLoopCCTSettings Settings => RoomLoopCCTModule.Settings;
        private CCTDataService CCT => RoomLoopCCTModule.CCTData;

        public LoopSessionTracker Session { get; } = new();

        public int LoopCount => Session.CompletedLoops;
        public int LoopDeaths => Session.TotalDeaths;
        public string LoopTag => Session.FormatTag;

        public float CurrentLoopSeconds { get; private set; }
        public float LastLoopSeconds { get; private set; }
        public float BestLoopSeconds { get; private set; } = -1f;

        public bool IsPickingEnd { get; private set; }

        private bool pendingTeleport;
        private bool wipeInProgress;
        private bool teleportExecuting;
        private float teleportCooldown;
        private float pendingTimer;
        private string pendingTargetRoom;
        private string pendingChapterUID;
        private bool suppressNextEnterTrigger;
        private bool justStartedLoopReset;
        private string lastTrackedChapterUID;
        private string lastTrackedProfileId = "custom";
        private string lastTrackedProfileLabel = "CUSTOM";
        private string deferredStartRoom;
        private string deferredChapterUID;

        /// <summary>Non-custom profiles (cp:*, cct:*, saved:*) persist stats across sessions.</summary>
        public static bool IsPersistentProfile(string profileId) {
            return !string.IsNullOrEmpty(profileId)
                   && !string.Equals(profileId, "custom", StringComparison.OrdinalIgnoreCase);
        }

        public void SaveActiveSessionIfPersistent() {
            if (IsPersistentProfile(lastTrackedProfileId)
                && !string.IsNullOrEmpty(lastTrackedChapterUID)
                && Session.HasAnyData) {
                Session.SaveToDisk(lastTrackedChapterUID, lastTrackedProfileId, lastTrackedProfileLabel, LastLoopSeconds, BestLoopSeconds);
            }
        }

        private bool LoadOrResetSession(string chapterUID, string profileId, string profileLabel) {
            lastTrackedChapterUID = chapterUID;
            lastTrackedProfileId = profileId ?? "custom";
            lastTrackedProfileLabel = profileLabel ?? lastTrackedProfileId;
            CurrentLoopSeconds = 0f;

            if (IsPersistentProfile(lastTrackedProfileId)
                && Session.TryLoadFromDisk(chapterUID, lastTrackedProfileId, out var snap)) {
                LastLoopSeconds = snap.LastLoopSeconds;
                BestLoopSeconds = snap.BestLoopSeconds;
                return true;
            }

            Session.Reset();
            LastLoopSeconds = 0f;
            BestLoopSeconds = -1f;
            return false;
        }

        private bool IsBusy => pendingTeleport || wipeInProgress || teleportExecuting;

        public string ToastMessage { get; private set; }
        public float ToastTimer { get; private set; }
        public Color ToastColor { get; private set; } = Color.LightGreen;

        public void ShowToast(string message, Color color, float duration = -1f) {
            ToastMessage = message;
            ToastColor = color;
            float fallback = Math.Max(0.4f, Settings.ToastDurationTenths * 0.1f);
            ToastTimer = duration > 0f ? duration : fallback;
        }

        public void ResetStats() {
            Session.Reset();
            CurrentLoopSeconds = 0f;
            LastLoopSeconds = 0f;
            BestLoopSeconds = -1f;
            if (IsPersistentProfile(lastTrackedProfileId) && !string.IsNullOrEmpty(lastTrackedChapterUID)) {
                LoopSessionTracker.DeleteFromDisk(lastTrackedChapterUID, lastTrackedProfileId);
            }
            ShowToast(UiText.T("Loop stats reset (#1-1)", "循环统计已重置 (#1-1)"), Color.CornflowerBlue, 1.8f);
        }

        public void CancelPending() {
            pendingTeleport = false;
            wipeInProgress = false;
            teleportExecuting = false;
            teleportCooldown = 0f;
            pendingTimer = 0f;
            pendingTargetRoom = null;
        }

        public static string GetSoundEvent(StreakSoundType type) => type switch {
            StreakSoundType.SeedComplete => "event:/game/general/seed_complete_berry",
            StreakSoundType.Secret => "event:/game/general/secret_revealed",
            StreakSoundType.Checkpoint => "event:/game/07_summit/checkpoint_confetti",
            StreakSoundType.Goldberry => "event:/ui/postgame/goldberry_count",
            _ => "event:/game/general/strawberry_get"
        };

        private void CheckStreakMilestone(int streak) {
            if (!Settings.EnableStreakSound || streak <= 0) return;
            int m = Math.Max(1, Settings.StreakMilestone);
            bool reached = Settings.StreakRepeatMode == StreakRepeatMode.ExactOnly
                ? streak == m
                : (streak % m == 0);

            if (reached) {
                try {
                    Audio.Play(GetSoundEvent(Settings.StreakSound));
                } catch (Exception ex) {
                    Logger.Log(LogLevel.Warn, "RoomLoopCCT", $"Failed to play streak SFX: {ex.Message}");
                }
                ShowToast(UiText.T($"STREAK MILESTONE x{streak}!", $"连续通过达成 x{streak}！"), new Color(255, 220, 75), 3.0f);
            }
        }

        private void OnLoopActivated(AreaKey area, string profileId, string profileLabel, string startRoom, string toastMsg, Color toastColor) {
            string uid = CCTDataService.GetChapterUID(area);
            SaveActiveSessionIfPersistent();
            bool loaded = LoadOrResetSession(uid, profileId, profileLabel);
            justStartedLoopReset = true;

            if (loaded && Session.HasAnyData) {
                toastMsg = $"{toastMsg}  [{Session.FormatTag}]";
            }

            ShowToast(toastMsg, toastColor, 2.6f);

            if (Settings.AutoTeleportOnLoopSet && !string.IsNullOrEmpty(startRoom)) {
                TeleportToStartImmediate(area, startRoom);
            }
        }

        private static bool IsMenuOpenOrPaused(Level level) {
            // TextMenu is NOT [Tracked] in Monocle, so Tracker.GetEntity<TextMenu>() throws KeyNotFoundException!
            return level == null || level.Paused || level.Entities.FindFirst<TextMenu>() != null;
        }

        public void TeleportToStartImmediate(AreaKey area, string startRoom) {
            if (string.IsNullOrEmpty(startRoom)) return;

            // Case 1: In active gameplay Level
            if (Engine.Scene is Level lvl && lvl.Session != null) {
                if (lvl.Session.MapData.Get(startRoom) == null) return;
                CancelPending();

                // CRITICAL: Never call Level.Reload() while paused or while a TextMenu (Mod Options) is open!
                // Unloading Level destroys the active TextMenu while leaving level.Paused = true (softlock).
                // Defer until the player closes the menu and resumes gameplay.
                if (IsMenuOpenOrPaused(lvl)) {
                    deferredStartRoom = startRoom;
                    deferredChapterUID = CCTDataService.GetChapterUID(area);
                    Logger.Log(LogLevel.Info, "RoomLoopCCT", $"Deferred teleport to '{startRoom}' until pause menu closes");
                    return;
                }

                deferredStartRoom = null;
                deferredChapterUID = null;
                ExecuteTeleport(lvl, startRoom, wipeAfter: false);
                return;
            }

            // Case 2: In F6 Debug Map (MapEditor)
            if (Engine.Scene is MapEditor) {
                try {
                    MapData md = AreaData.Get(area)?.Mode[(int)area.Mode]?.MapData;
                    if (md == null || md.Get(startRoom) == null) return;
                    CancelPending();
                    deferredStartRoom = null;
                    deferredChapterUID = null;
                    suppressNextEnterTrigger = true;
                    var session = new Session(area) {
                        FirstLevel = false,
                        Level = startRoom,
                        StartedFromBeginning = false
                    };
                    Engine.Scene = new LevelLoader(session);
                } catch (Exception ex) {
                    suppressNextEnterTrigger = false;
                    Logger.Log(LogLevel.Error, "RoomLoopCCT", $"Debug map auto-teleport to '{startRoom}' failed: {ex}");
                }
            }
        }

        // ---------- Profiles & Segments ----------

        public List<LoopProfile> GetProfiles(AreaKey area) {
            string uid = CCTDataService.GetChapterUID(area);
            if (!string.Equals(CCT.CurrentChapterUID, uid, StringComparison.OrdinalIgnoreCase)) {
                try {
                    MapData md = AreaData.Get(area)?.Mode[(int)area.Mode]?.MapData;
                    CCT.EnsureChapterLoaded(area, md, forceReload: false);
                } catch {
                    // Ignore lookup failure outside valid area
                }
            }

            var cfg = Settings.GetChapterConfig(uid);
            var list = new List<LoopProfile>();

            list.Add(new LoopProfile {
                Id = "custom",
                Label = "CUSTOM",
                Kind = "CUSTOM",
                StartRoom = cfg?.StartRoom,
                EndRoom = cfg?.EndRoom,
                RoomCount = 0
            });

            if (cfg?.SavedSegments != null) {
                foreach (var seg in cfg.SavedSegments) {
                    if (seg == null || string.IsNullOrWhiteSpace(seg.Name)) continue;
                    list.Add(new LoopProfile {
                        Id = $"saved:{seg.Name}",
                        Label = $"SEG: {seg.Name}",
                        Kind = "SAVED",
                        StartRoom = seg.StartRoom,
                        EndRoom = seg.EndRoom
                    });
                }
            }

            bool includeCps = Settings.EnableCheckpointLoopsGlobal && (cfg?.EnableCheckpointLoops ?? true);
            if (includeCps && string.Equals(CCT.CurrentChapterUID, uid, StringComparison.OrdinalIgnoreCase)) {
                for (int i = 0; i < CCT.CheckpointRanges.Count; i++) {
                    var cp = CCT.CheckpointRanges[i];
                    list.Add(new LoopProfile {
                        Id = $"cp:{i}",
                        Label = $"CP: {cp.Abbreviation}",
                        Kind = "CP",
                        StartRoom = cp.StartRoom,
                        EndRoom = cp.EndRoom,
                        RoomCount = cp.RoomCount
                    });
                }
            }

            if (string.Equals(CCT.CurrentChapterUID, uid, StringComparison.OrdinalIgnoreCase)) {
                foreach (var seg in CCT.AvailableSegments) {
                    list.Add(new LoopProfile {
                        Id = $"cct:{seg.Index}",
                        Label = $"CCT: {seg.Name}",
                        Kind = "CCT",
                        StartRoom = seg.StartRoom,
                        EndRoom = seg.EndRoom,
                        RoomCount = seg.RoomCount
                    });
                }
            }

            return list;
        }

        /// <summary>
        /// Materializes all detected checkpoints for the chapter into persistent SavedSegments in modsettings.
        /// </summary>
        public int GenerateCheckpointSegments(AreaKey area) {
            string uid = CCTDataService.GetChapterUID(area);
            MapData md = AreaData.Get(area)?.Mode[(int)area.Mode]?.MapData;
            CCT.ForceRefresh(area, md);

            if (CCT.CheckpointRanges.Count == 0) {
                ShowToast(UiText.T("No checkpoints found in this chapter", "本章未检测到 Checkpoint"), Color.Orange);
                return 0;
            }

            var cfg = Settings.GetOrCreateChapterConfig(uid);
            cfg.SavedSegments ??= new List<SavedLoopSegment>();

            int added = 0;
            foreach (var cp in CCT.CheckpointRanges) {
                string segName = $"CP-{cp.Abbreviation}";
                var existing = cfg.SavedSegments.Find(s => string.Equals(s.Name, segName, StringComparison.OrdinalIgnoreCase));
                if (existing != null) {
                    existing.StartRoom = cp.StartRoom;
                    existing.EndRoom = cp.EndRoom;
                } else {
                    cfg.SavedSegments.Add(new SavedLoopSegment {
                        Name = segName,
                        StartRoom = cp.StartRoom,
                        EndRoom = cp.EndRoom
                    });
                    added++;
                }
            }

            RoomLoopCCTModule.Instance.SaveSettings();
            ShowToast(UiText.T($"Generated {CCT.CheckpointRanges.Count} CP loops ({added} new)", $"已生成 {CCT.CheckpointRanges.Count} 个 CP 循环（新增 {added} 个）"), new Color(95, 235, 165));
            Logger.Log(LogLevel.Info, "RoomLoopCCT", $"[{uid}] Generated {CCT.CheckpointRanges.Count} CP loops into SavedSegments ({added} new)");
            return CCT.CheckpointRanges.Count;
        }

        public LoopProfile GetActiveProfile(AreaKey area, out int index, out List<LoopProfile> allProfiles) {
            string uid = CCTDataService.GetChapterUID(area);
            var cfg = Settings.GetChapterConfig(uid);
            allProfiles = GetProfiles(area);

            string desired = string.IsNullOrEmpty(cfg?.ActiveProfileId) ? "custom" : cfg.ActiveProfileId;
            index = allProfiles.FindIndex(p => string.Equals(p.Id, desired, StringComparison.OrdinalIgnoreCase));
            if (index < 0) index = 0;
            return allProfiles[index];
        }

        public ChapterLoopConfig GetActiveConfig(AreaKey area) {
            string uid = CCTDataService.GetChapterUID(area);
            return Settings.GetChapterConfig(uid);
        }

        public bool IsLoopReady(AreaKey area, out LoopProfile activeProfile) {
            var cfg = GetActiveConfig(area);
            activeProfile = GetActiveProfile(area, out _, out _);
            bool cfgEnabled = cfg?.Enabled ?? true;
            return Settings.LoopEnabled && cfgEnabled && activeProfile != null && activeProfile.IsValid;
        }

        public void SetActiveProfile(AreaKey area, string profileId) {
            string uid = CCTDataService.GetChapterUID(area);
            var cfg = Settings.GetOrCreateChapterConfig(uid);
            var profiles = GetProfiles(area);
            var match = profiles.Find(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (match == null) {
                ShowToast(UiText.T($"Profile not found: {profileId}", $"未找到分段: {profileId}"), Color.OrangeRed, 2.0f);
                return;
            }

            cfg.ActiveProfileId = match.Id;
            cfg.Enabled = true;
            IsPickingEnd = false;
            CancelPending();
            RoomLoopCCTModule.Instance.SaveSettings();

            string range = match.IsValid ? $"{match.StartRoom} -> {match.EndRoom}" : UiText.T("(unset)", "(未设置)");
            string msg = UiText.T($"Profile: {match.Label}  [{range}]", $"已切换分段: {match.Label}  [{range}]");

            if (match.IsValid) {
                OnLoopActivated(area, match.Id, match.Label, match.StartRoom, msg, new Color(115, 220, 255));
            } else {
                SaveActiveSessionIfPersistent();
                LoadOrResetSession(uid, match.Id, match.Label);
                ShowToast(msg, new Color(115, 220, 255));
            }
            Logger.Log(LogLevel.Info, "RoomLoopCCT", $"[{uid}] ActiveProfile = {match.Id} ({range})");
        }

        public void CycleProfile(AreaKey area, int direction) {
            var profiles = GetProfiles(area);
            if (profiles.Count == 0) return;

            GetActiveProfile(area, out int idx, out _);
            int nextIdx = (idx + direction) % profiles.Count;
            if (nextIdx < 0) nextIdx += profiles.Count;

            SetActiveProfile(area, profiles[nextIdx].Id);
        }

        public bool SaveCustomAsSegment(AreaKey area, string name) {
            if (string.IsNullOrWhiteSpace(name)) {
                ShowToast(UiText.T("Segment name cannot be empty", "分段名称不能为空"), Color.OrangeRed);
                return false;
            }
            string cleanName = name.Trim();
            string uid = CCTDataService.GetChapterUID(area);
            var cfg = Settings.GetOrCreateChapterConfig(uid);
            if (string.IsNullOrEmpty(cfg.StartRoom) || string.IsNullOrEmpty(cfg.EndRoom)) {
                var active = GetActiveProfile(area, out _, out _);
                if (!active.IsValid) {
                    ShowToast(UiText.T("Set Start & End rooms first", "请先设置起点和终点房间"), Color.Orange);
                    return false;
                }
                cfg.StartRoom = active.StartRoom;
                cfg.EndRoom = active.EndRoom;
            }

            cfg.SavedSegments ??= new List<SavedLoopSegment>();
            var existing = cfg.SavedSegments.Find(s => string.Equals(s.Name, cleanName, StringComparison.OrdinalIgnoreCase));
            if (existing != null) {
                existing.StartRoom = cfg.StartRoom;
                existing.EndRoom = cfg.EndRoom;
            } else {
                cfg.SavedSegments.Add(new SavedLoopSegment {
                    Name = cleanName,
                    StartRoom = cfg.StartRoom,
                    EndRoom = cfg.EndRoom
                });
            }

            cfg.ActiveProfileId = $"saved:{cleanName}";
            // Carry over current stats into the newly saved named segment and persist immediately
            lastTrackedChapterUID = uid;
            lastTrackedProfileId = cfg.ActiveProfileId;
            lastTrackedProfileLabel = $"SEG: {cleanName}";
            Session.SaveToDisk(uid, lastTrackedProfileId, lastTrackedProfileLabel, LastLoopSeconds, BestLoopSeconds);
            RoomLoopCCTModule.Instance.SaveSettings();
            ShowToast(UiText.T($"Saved SEG: {cleanName} ({cfg.StartRoom} -> {cfg.EndRoom})", $"已保存分段: {cleanName} ({cfg.StartRoom} -> {cfg.EndRoom})"), new Color(95, 235, 165));
            return true;
        }

        public bool DeleteSavedSegment(AreaKey area, string name) {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string uid = CCTDataService.GetChapterUID(area);
            var cfg = Settings.GetChapterConfig(uid);
            if (cfg?.SavedSegments == null) return false;

            int removed = cfg.SavedSegments.RemoveAll(s => string.Equals(s.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (removed > 0) {
                LoopSessionTracker.DeleteFromDisk(uid, $"saved:{name.Trim()}");
                if (string.Equals(cfg.ActiveProfileId, $"saved:{name.Trim()}", StringComparison.OrdinalIgnoreCase)) {
                    cfg.ActiveProfileId = "custom";
                }
                RoomLoopCCTModule.Instance.SaveSettings();
                ShowToast(UiText.T($"Deleted SEG: {name.Trim()}", $"已删除分段: {name.Trim()}"), Color.Gold);
                return true;
            }
            return false;
        }

        // ---------- Single-button & explicit room picking ----------

        public void PickRoomSingleButton(AreaKey area, string roomName) {
            if (string.IsNullOrEmpty(roomName)) return;
            string uid = CCTDataService.GetChapterUID(area);
            var cfg = Settings.GetOrCreateChapterConfig(uid);
            cfg.ActiveProfileId = "custom";
            cfg.Enabled = true;

            if (!IsPickingEnd || string.IsNullOrEmpty(cfg.StartRoom)) {
                cfg.StartRoom = roomName;
                cfg.EndRoom = null;
                IsPickingEnd = true;
                CancelPending();
                Session.Reset();
                RoomLoopCCTModule.Instance.SaveSettings();
                ShowToast(UiText.T($"[1/2] START = {roomName}  (press again on END)", $"[1/2] 起点 = {roomName}（再按一次选终点）"), new Color(80, 235, 140), 3.0f);
                Logger.Log(LogLevel.Info, "RoomLoopCCT", $"[{uid}] Picked START = {roomName}");
            } else {
                cfg.EndRoom = roomName;
                IsPickingEnd = false;
                CancelPending();
                RoomLoopCCTModule.Instance.SaveSettings();
                string note = string.Equals(cfg.StartRoom, cfg.EndRoom, StringComparison.OrdinalIgnoreCase)
                    ? UiText.T(" (single-room)", "（单房循环）")
                    : "";
                string msg = UiText.T($"[2/2] CUSTOM: {cfg.StartRoom} -> {cfg.EndRoom}{note}", $"[2/2] 已设置循环: {cfg.StartRoom} -> {cfg.EndRoom}{note}");
                OnLoopActivated(area, "custom", "CUSTOM", cfg.StartRoom, msg, new Color(255, 185, 85));
                Logger.Log(LogLevel.Info, "RoomLoopCCT", $"[{uid}] Picked END = {roomName} (loop: {cfg.StartRoom} -> {cfg.EndRoom})");
            }
        }

        public void SetStartRoom(AreaKey area, string roomName) {
            string uid = CCTDataService.GetChapterUID(area);
            var cfg = Settings.GetOrCreateChapterConfig(uid);
            cfg.StartRoom = roomName;
            cfg.ActiveProfileId = "custom";
            cfg.Enabled = true;
            IsPickingEnd = string.IsNullOrEmpty(cfg.EndRoom);
            RoomLoopCCTModule.Instance.SaveSettings();
            if (!string.IsNullOrEmpty(cfg.EndRoom)) {
                OnLoopActivated(area, "custom", "CUSTOM", cfg.StartRoom, UiText.T($"CUSTOM: {cfg.StartRoom} -> {cfg.EndRoom}", $"已设置循环: {cfg.StartRoom} -> {cfg.EndRoom}"), new Color(80, 230, 140));
            } else {
                SaveActiveSessionIfPersistent();
                LoadOrResetSession(uid, "custom", "CUSTOM");
                ShowToast(UiText.T($"CUSTOM START: {roomName}", $"起点已设为: {roomName}"), new Color(80, 230, 140));
            }
        }

        public void SetEndRoom(AreaKey area, string roomName) {
            string uid = CCTDataService.GetChapterUID(area);
            var cfg = Settings.GetOrCreateChapterConfig(uid);
            cfg.EndRoom = roomName;
            cfg.ActiveProfileId = "custom";
            cfg.Enabled = true;
            IsPickingEnd = false;
            RoomLoopCCTModule.Instance.SaveSettings();
            if (!string.IsNullOrEmpty(cfg.StartRoom)) {
                OnLoopActivated(area, "custom", "CUSTOM", cfg.StartRoom, UiText.T($"CUSTOM: {cfg.StartRoom} -> {cfg.EndRoom}", $"已设置循环: {cfg.StartRoom} -> {cfg.EndRoom}"), new Color(255, 110, 110));
            } else {
                ShowToast(UiText.T($"CUSTOM END: {roomName}", $"终点已设为: {roomName}"), new Color(255, 110, 110));
            }
        }

        public void ClearRooms(AreaKey area) {
            string uid = CCTDataService.GetChapterUID(area);
            var cfg = Settings.GetOrCreateChapterConfig(uid);
            cfg.StartRoom = null;
            cfg.EndRoom = null;
            cfg.ActiveProfileId = "custom";
            IsPickingEnd = false;
            CancelPending();
            SaveActiveSessionIfPersistent();
            LoadOrResetSession(uid, "custom", "CUSTOM");
            RoomLoopCCTModule.Instance.SaveSettings();
            ShowToast(UiText.T("Custom loop cleared", "已清除自定义循环"), Color.Gold);
        }

        // ---------- Gameplay hooks & teleport execution ----------

        public void OnLevelLoaded(Level level, Player.IntroTypes playerIntro, bool isFromLoader) {
            string uid = CCTDataService.GetChapterUID(level.Session.Area);

            // Reload/restore session tracker when entering a different chapter or active profile
            var activeForLoad = GetActiveProfile(level.Session.Area, out _, out _);
            string desiredPid = activeForLoad?.Id ?? "custom";
            string desiredLabel = activeForLoad?.Label ?? "CUSTOM";
            if (!string.Equals(lastTrackedChapterUID, uid, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(lastTrackedProfileId, desiredPid, StringComparison.OrdinalIgnoreCase)) {
                SaveActiveSessionIfPersistent();
                LoadOrResetSession(uid, desiredPid, desiredLabel);
            }

            if (suppressNextEnterTrigger) {
                suppressNextEnterTrigger = false;
                justStartedLoopReset = false;
                return;
            }

            if (!isFromLoader) return;

            CancelPending();

            if (justStartedLoopReset) {
                justStartedLoopReset = false;
                return;
            }

            if (Settings.TriggerOnDebugTeleport
                && Settings.TriggerMode == LoopTriggerMode.OnEnterEnd
                && IsLoopReady(level.Session.Area, out var active)
                && !string.Equals(active.StartRoom, active.EndRoom, StringComparison.OrdinalIgnoreCase)
                && string.Equals(level.Session.Level, active.EndRoom, StringComparison.OrdinalIgnoreCase)) {
                ScheduleLoopTeleport(level, uid, active.StartRoom, endRoomToCredit: null);
            }
        }

        public bool HandleTransitionTo(Level level, LevelData next) {
            if (next == null || level?.Session == null) return false;
            if (!IsLoopReady(level.Session.Area, out var active)) return false;

            string uid = CCTDataService.GetChapterUID(level.Session.Area);
            string fromRoom = level.Session.Level;
            string toRoom = next.Name;
            bool sameStartEnd = string.Equals(active.StartRoom, active.EndRoom, StringComparison.OrdinalIgnoreCase);

            // Only suppress duplicate transitions involving the loop trigger boundary,
            // never block normal transitions (e.g., StartRoom -> Room2 after a loop reload).
            bool involvesEndTrigger = sameStartEnd
                ? string.Equals(fromRoom, active.EndRoom, StringComparison.OrdinalIgnoreCase) && !string.Equals(toRoom, active.StartRoom, StringComparison.OrdinalIgnoreCase)
                : (Settings.TriggerMode == LoopTriggerMode.OnEnterEnd
                    ? string.Equals(toRoom, active.EndRoom, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(fromRoom, active.EndRoom, StringComparison.OrdinalIgnoreCase) && !string.Equals(toRoom, active.StartRoom, StringComparison.OrdinalIgnoreCase));

            if (IsBusy || teleportCooldown > 0f) {
                return involvesEndTrigger;
            }

            Player player = level.Tracker.GetEntity<Player>();
            if (player == null || player.Dead) return false;

            if (sameStartEnd) {
                if (involvesEndTrigger) {
                    ScheduleLoopTeleport(level, uid, active.StartRoom, endRoomToCredit: fromRoom);
                    return true;
                }
                return false;
            }

            if (Settings.TriggerMode == LoopTriggerMode.OnEnterEnd) {
                if (involvesEndTrigger) {
                    if (!string.Equals(fromRoom, toRoom, StringComparison.OrdinalIgnoreCase)) {
                        Session.RecordRoomClear(fromRoom);
                    }
                    ScheduleLoopTeleport(level, uid, active.StartRoom, endRoomToCredit: null);
                } else if (!string.Equals(fromRoom, toRoom, StringComparison.OrdinalIgnoreCase)) {
                    Session.RecordRoomClear(fromRoom);
                }
                return false;
            } else {
                if (involvesEndTrigger) {
                    ScheduleLoopTeleport(level, uid, active.StartRoom, endRoomToCredit: fromRoom);
                    return true;
                }
                if (!string.Equals(fromRoom, toRoom, StringComparison.OrdinalIgnoreCase)) {
                    Session.RecordRoomClear(fromRoom);
                }
                return false;
            }
        }

        public void OnPlayerDie(Level level) {
            if (level?.Session != null) {
                string room = level.Session.Level;
                string uid = CCTDataService.GetChapterUID(level.Session.Area);
                if (!string.Equals(lastTrackedChapterUID, uid, StringComparison.OrdinalIgnoreCase)) {
                    lastTrackedChapterUID = uid;
                    Session.Reset();
                }

                // Always record deaths in the active chapter session (even if LoopEnabled is temporarily toggled off)
                Session.RecordDeath(room);
                SaveActiveSessionIfPersistent();
                Logger.Log(LogLevel.Info, "RoomLoopCCT", $"[{uid}] Death recorded in '{room}' -> {Session.FormatTag} (deaths={Session.TotalDeaths})");
            }
            CancelPending();
        }

        public bool ShouldInterceptAreaComplete(Level level) {
            return Settings.LoopOnHeartCollect
                   && level?.Session != null
                   && IsLoopReady(level.Session.Area, out _);
        }

        /// <summary>
        /// Called when a Crystal Heart / chapter end tries to complete and exit the area while a loop is active.
        /// Counts the loop as cleared and smoothly reloads StartRoom instead of exiting gameplay.
        /// </summary>
        public void HandleAreaCompleteLoop(Level level) {
            if (level?.Session == null) return;
            if (!IsLoopReady(level.Session.Area, out var active)) return;
            if (wipeInProgress || teleportExecuting) return;

            CancelPending();

            // Restore level/session state cleared by HeartGem / ending cutscenes
            level.Completed = false;
            level.PauseLock = false;
            level.CanRetry = true;
            level.Frozen = false;
            level.InCutscene = false;
            level.Session.HeartGem = false;
            level.Session.FirstLevel = false;

            string uid = CCTDataService.GetChapterUID(level.Session.Area);
            string target = active.StartRoom;
            Logger.Log(LogLevel.Info, "RoomLoopCCT", $"[{uid}] Heart/AreaComplete intercepted in '{level.Session.Level}' -> looping to start '{target}'");

            pendingTargetRoom = target;
            pendingCreditRoom = level.Session.Level;
            pendingChapterUID = uid;
            // Execute reload immediately (avoid racing with any SpotlightWipe/ScreenWipe already created by HeartGem)
            TriggerTeleportNow(level, skipPreWipe: true);
        }

        public void ToggleDeathRespawnMode() {
            Settings.DeathRespawnMode = Settings.DeathRespawnMode == LoopDeathRespawnMode.CurrentRoom
                ? LoopDeathRespawnMode.StartRoom
                : LoopDeathRespawnMode.CurrentRoom;
            RoomLoopCCTModule.Instance.SaveSettings();
            string msg = Settings.DeathRespawnMode == LoopDeathRespawnMode.StartRoom
                ? UiText.T("On Death: Respawn at START", "死亡复活: 传送回起点")
                : UiText.T("On Death: Respawn in CURRENT room", "死亡复活: 留在当前房间");
            ShowToast(msg, Settings.DeathRespawnMode == LoopDeathRespawnMode.StartRoom ? new Color(255, 190, 90) : new Color(130, 205, 255));
        }

        /// <summary>
        /// Safely clears Player.triggersInside BEFORE Level.UnloadLevel() runs.
        /// Prevents vanilla Celeste's CameraTargetTrigger.OnLeave NullReferenceException when
        /// EntityList.UpdateLists() removes the trigger (nulling trigger.Scene) before Player.Removed().
        /// </summary>
        private static void SafelyClearPlayerTriggers(Level level) {
            if (level == null || PlayerTriggersInsideField == null) return;
            Player player = level.Tracker.GetEntity<Player>();
            if (player == null) return;

            if (PlayerTriggersInsideField.GetValue(player) is HashSet<Trigger> triggers && triggers.Count > 0) {
                var snapshot = new List<Trigger>(triggers);
                triggers.Clear();
                foreach (var t in snapshot) {
                    if (t == null) continue;
                    try {
                        t.Triggered = false;
                        if (t.Scene != null && player.Scene != null) {
                            t.OnLeave(player);
                        }
                    } catch {
                        // Ignore third-party trigger cleanup errors while unloading room
                    }
                }
            }
        }

        /// <summary>
        /// Redirects cleanly to StartRoom via native Level.Reload():
        /// clears active triggers, stale transition coroutine, resets camera/particles/wind/time-rate,
        /// and falls back to LevelLoader if a mod hook fails mid-reload (never leaving a corrupted Level).
        /// </summary>
        public void RespawnAtLoopStart(Level level, string startRoom) {
            if (level?.Session == null || string.IsNullOrEmpty(startRoom)) {
                if (level != null) SafelyClearPlayerTriggers(level);
                level?.Reload();
                return;
            }

            LevelData startData = level.Session.MapData.Get(startRoom);
            if (startData == null) {
                ShowToast(UiText.T($"Missing start room: {startRoom}", $"找不到起点房间: {startRoom}"), Color.OrangeRed, 3.0f);
                SafelyClearPlayerTriggers(level);
                level.Reload();
                return;
            }

            AreaKey area = level.Session.Area;
            Vector2 respawnPos = startData.DefaultSpawn
                ?? (startData.Spawns != null && startData.Spawns.Count > 0
                    ? startData.Spawns[0]
                    : level.Session.GetSpawnPoint(new Vector2(startData.Bounds.Center.X, startData.Bounds.Center.Y)));

            suppressNextEnterTrigger = true;
            teleportCooldown = 0.45f;

            // Leave all triggers cleanly while their Scene is still valid (fixes CameraTargetTrigger.OnLeave NRE)
            SafelyClearPlayerTriggers(level);

            // Clear any interrupted transition coroutine and ensure next room transition duration is valid
            LevelTransitionField?.SetValue(level, null);
            level.InCutscene = false;
            level.NextTransitionDuration = Level.DefaultTransitionDuration;

            level.Session.Level = startRoom;
            level.Session.RespawnPoint = respawnPos;

            try {
                level.Reload();
                Logger.Log(LogLevel.Info, "RoomLoopCCT", $"Reloaded to loop start '{startRoom}' ({Session.FormatTag})");
            } catch (Exception ex) {
                // Never leave a half-unloaded Level (where Player.level == null causes TAS.GameInfo etc. to crash)
                Logger.Log(LogLevel.Error, "RoomLoopCCT", $"Level.Reload to '{startRoom}' failed, falling back to LevelLoader: {ex}");
                var fallbackSession = new Session(area) {
                    FirstLevel = false,
                    Level = startRoom,
                    StartedFromBeginning = false,
                    RespawnPoint = respawnPos
                };
                Engine.Scene = new LevelLoader(fallbackSession);
            }
        }

        private string pendingCreditRoom;

        private void ScheduleLoopTeleport(Level level, string uid, string startRoom, string endRoomToCredit) {
            if (IsBusy || teleportCooldown > 0f) return;
            if (level.Session.MapData.Get(startRoom) == null) {
                ShowToast(UiText.T($"Missing start room: {startRoom}", $"找不到起点房间: {startRoom}"), Color.OrangeRed, 3.0f);
                return;
            }

            pendingTeleport = true;
            pendingTargetRoom = startRoom;
            pendingCreditRoom = endRoomToCredit;
            pendingChapterUID = uid;
            pendingTimer = Math.Max(0f, Settings.TeleportDelayTenths * 0.1f);

            if (pendingTimer <= 0.001f) {
                TriggerTeleportNow(level);
            }
        }

        public void Update(float dt, Level level) {
            if (ToastTimer > 0f) {
                ToastTimer = Math.Max(0f, ToastTimer - Engine.RawDeltaTime);
            }

            if (level == null) return;

            // Execute any teleport deferred from Mod Options as soon as the pause menu closes
            if (!string.IsNullOrEmpty(deferredStartRoom)
                && !IsMenuOpenOrPaused(level)
                && !IsBusy) {
                string uid = CCTDataService.GetChapterUID(level.Session.Area);
                string target = deferredStartRoom;
                string expectedUid = deferredChapterUID;
                deferredStartRoom = null;
                deferredChapterUID = null;
                if (string.Equals(uid, expectedUid, StringComparison.OrdinalIgnoreCase)
                    && level.Session.MapData.Get(target) != null) {
                    ExecuteTeleport(level, target, wipeAfter: false);
                    return;
                }
            }

            if (teleportCooldown > 0f && !IsBusy) {
                teleportCooldown = Math.Max(0f, teleportCooldown - Engine.RawDeltaTime);
            }

            if (!level.Paused && !level.InCutscene) {
                CurrentLoopSeconds += dt;
                if (IsLoopReady(level.Session.Area, out _)) {
                    Session.AddRoomTime(level.Session.Level, dt);
                }
            }

            if (pendingTeleport && !wipeInProgress && !teleportExecuting) {
                string uid = CCTDataService.GetChapterUID(level.Session.Area);
                if (!string.Equals(uid, pendingChapterUID, StringComparison.OrdinalIgnoreCase)) {
                    CancelPending();
                    return;
                }

                if (level.Paused || level.InCutscene) return;

                pendingTimer -= dt;
                if (pendingTimer <= 0f) {
                    TriggerTeleportNow(level);
                }
            }
        }

        private void TriggerTeleportNow(Level level, bool skipPreWipe = false) {
            if (wipeInProgress || teleportExecuting || string.IsNullOrEmpty(pendingTargetRoom)) return;
            string target = pendingTargetRoom;
            string creditRoom = pendingCreditRoom;
            pendingTeleport = false;
            pendingCreditRoom = null;

            if (level.Session.MapData.Get(target) == null) {
                ShowToast(UiText.T($"Missing start room: {target}", $"找不到起点房间: {target}"), Color.OrangeRed, 3.0f);
                return;
            }

            if (!string.IsNullOrEmpty(creditRoom)) {
                Session.RecordRoomClear(creditRoom);
            }

            var (doneNum, triesTaken, streak) = Session.RecordLoopComplete();

            LastLoopSeconds = CurrentLoopSeconds;
            if (LastLoopSeconds > 0.05f && (BestLoopSeconds < 0f || LastLoopSeconds < BestLoopSeconds)) {
                BestLoopSeconds = LastLoopSeconds;
            }
            CurrentLoopSeconds = 0f;

            if (Settings.ShowLoopToast) {
                int deathsInLoop = Math.Max(0, triesTaken - 1);
                string timeText = Settings.TimeFormat == TimeDisplayFormat.Hidden
                    ? ""
                    : $"  ({CCTDataService.FormatSeconds(LastLoopSeconds, Settings.TimeFormat)})";
                ShowToast(
                    UiText.T($"LOOP #{doneNum} DONE ({deathsInLoop} deaths) -> {Session.FormatTag}{timeText}",
                             $"循环 #{doneNum} 完成 ({deathsInLoop}次死亡) -> {Session.FormatTag}{timeText}"),
                    new Color(90, 235, 165));
            }

            CheckStreakMilestone(streak);
            SaveActiveSessionIfPersistent();

            CCT.EnsureChapterLoaded(level.Session.Area, level.Session.MapData, forceReload: false);
            CCT.MergeLiveInteropAttempts();

            if (!skipPreWipe && Settings.UseScreenWipe && level.Wipe == null) {
                wipeInProgress = true;
                level.DoScreenWipe(wipeIn: false, onComplete: () => {
                    ExecuteTeleport(level, target, wipeAfter: true);
                });
            } else {
                ExecuteTeleport(level, target, wipeAfter: Settings.UseScreenWipe);
            }
        }

        private void ExecuteTeleport(Level level, string targetRoom, bool wipeAfter) {
            teleportExecuting = true;
            level.OnEndOfFrame += () => {
                try {
                    if (Engine.Scene != level) return;

                    // Safety belt: never reload while a TextMenu / pause overlay is active
                    if (IsMenuOpenOrPaused(level)) {
                        deferredStartRoom = targetRoom;
                        deferredChapterUID = CCTDataService.GetChapterUID(level.Session.Area);
                        return;
                    }

                    // Do NOT require player != null here: Level.Reload() safely spawns Player in targetRoom
                    // even if a heart/cutscene removed or disabled the player entity on that frame.
                    RespawnAtLoopStart(level, targetRoom);

                    if (wipeAfter) {
                        level.DoScreenWipe(wipeIn: true);
                    }
                } catch (Exception ex) {
                    suppressNextEnterTrigger = false;
                    Logger.Log(LogLevel.Error, "RoomLoopCCT", $"Reload to '{targetRoom}' failed: {ex}");
                    ShowToast(UiText.T($"Teleport failed: {targetRoom}", $"传送失败: {targetRoom}"), Color.Red, 3.0f);
                } finally {
                    wipeInProgress = false;
                    teleportExecuting = false;
                    pendingTargetRoom = null;
                }
            };
        }
    }
}
