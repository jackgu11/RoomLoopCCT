using System;
using System.Collections.Generic;
using Celeste.Mod.RoomLoopCCT.Data;
using Celeste.Mod.RoomLoopCCT.Features;
using Celeste.Mod.RoomLoopCCT.UI;
using FMOD.Studio;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.RoomLoopCCT {
    public class RoomLoopCCTModule : EverestModule {
        public static RoomLoopCCTModule Instance { get; private set; }

        public override Type SettingsType => typeof(RoomLoopCCTSettings);
        public static RoomLoopCCTSettings Settings => (RoomLoopCCTSettings)Instance._Settings;

        public static CCTDataService CCTData { get; } = new();
        public static LoopManager Loops { get; } = new();
        public static DebugMapOverlay DebugMap { get; } = new();
        public static CCTDashboardRenderer Dashboard { get; } = new();

        public RoomLoopCCTModule() {
            Instance = this;
        }

        public override void Load() {
            // Optional ModInterop link to ConsistencyTracker
            CCTInterop.Initialize();

            Everest.Events.Level.OnLoadLevel += OnLevelLoadLevel;
            Everest.Events.Level.OnExit += OnLevelExit;
            Everest.Events.Player.OnDie += OnPlayerDie;

            On.Celeste.Level.TransitionTo += OnLevelTransitionTo;
            On.Celeste.Level.Update += OnLevelUpdate;
            On.Celeste.Level.Render += OnLevelRender;
            On.Celeste.PlayerDeadBody.End += OnPlayerDeadBodyEnd;
            On.Celeste.Level.RegisterAreaComplete += OnLevelRegisterAreaComplete;
            On.Celeste.Level.CompleteArea_bool_bool_bool += OnLevelCompleteArea;
            On.Celeste.HeartGem.RegisterAsCollected += OnHeartGemRegisterAsCollected;

            DebugMap.Hook();

            Logger.Log(LogLevel.Info, "RoomLoopCCT", $"Loaded! CCT ModInterop available: {CCTInterop.IsAvailable}");
        }

        public override void Unload() {
            Everest.Events.Level.OnLoadLevel -= OnLevelLoadLevel;
            Everest.Events.Level.OnExit -= OnLevelExit;
            Everest.Events.Player.OnDie -= OnPlayerDie;

            On.Celeste.Level.TransitionTo -= OnLevelTransitionTo;
            On.Celeste.Level.Update -= OnLevelUpdate;
            On.Celeste.Level.Render -= OnLevelRender;
            On.Celeste.PlayerDeadBody.End -= OnPlayerDeadBodyEnd;
            On.Celeste.Level.RegisterAreaComplete -= OnLevelRegisterAreaComplete;
            On.Celeste.Level.CompleteArea_bool_bool_bool -= OnLevelCompleteArea;
            On.Celeste.HeartGem.RegisterAsCollected -= OnHeartGemRegisterAsCollected;

            DebugMap.Unhook();
        }

        private void OnLevelLoadLevel(Level level, Player.IntroTypes playerIntro, bool isFromLoader) {
            if (level?.Session == null) return;
            CCTData.EnsureChapterLoaded(level.Session.Area, level.Session.MapData, forceReload: isFromLoader);
            CCTData.MergeLiveInteropAttempts();
            Loops.OnLevelLoaded(level, playerIntro, isFromLoader);
        }

        private void OnLevelExit(Level level, LevelExit exit, LevelExit.Mode mode, Session session, HiresSnow snow) {
            Loops.SaveActiveSessionIfPersistent();
            Loops.CancelPending();
            Dashboard.Close();
        }

        private void OnPlayerDie(Player player) {
            Level level = Engine.Scene as Level;
            Loops.OnPlayerDie(level);
            if (level != null) {
                CCTData.EnsureChapterLoaded(level.Session.Area, level.Session.MapData, forceReload: false);
                CCTData.MergeLiveInteropAttempts();
            }
        }

        private void OnPlayerDeadBodyEnd(On.Celeste.PlayerDeadBody.orig_End orig, PlayerDeadBody self) {
            if (Settings.DeathRespawnMode == LoopDeathRespawnMode.StartRoom
                && !self.HasGolden
                && self.DeathAction == null
                && Engine.Scene is Level level
                && level.Session != null
                && Loops.IsLoopReady(level.Session.Area, out var active)
                && !string.Equals(level.Session.Level, active.StartRoom, StringComparison.OrdinalIgnoreCase)) {
                self.DeathAction = () => Loops.RespawnAtLoopStart(level, active.StartRoom);
            }

            orig(self);
        }

        private void OnHeartGemRegisterAsCollected(On.Celeste.HeartGem.orig_RegisterAsCollected orig, HeartGem self, Level level, string poemID) {
            if (Loops.ShouldInterceptAreaComplete(level)) {
                // Keep HeartGem uncollected in session so it respawns on the next loop
                return;
            }
            orig(self, level, poemID);
        }

        private void OnLevelRegisterAreaComplete(On.Celeste.Level.orig_RegisterAreaComplete orig, Level self) {
            if (Loops.ShouldInterceptAreaComplete(self)) {
                return;
            }
            orig(self);
        }

        private ScreenWipe OnLevelCompleteArea(On.Celeste.Level.orig_CompleteArea_bool_bool_bool orig, Level self, bool spotlightWipe, bool skipScreenWipe, bool skipCompleteScreen) {
            if (Loops.ShouldInterceptAreaComplete(self)) {
                Loops.HandleAreaCompleteLoop(self);
                return null;
            }
            return orig(self, spotlightWipe, skipScreenWipe, skipCompleteScreen);
        }

        private void OnLevelTransitionTo(On.Celeste.Level.orig_TransitionTo orig, Level self, LevelData next, Vector2 direction) {
            // Update CCT data whenever changing rooms
            CCTData.EnsureChapterLoaded(self.Session.Area, self.Session.MapData, forceReload: false);
            CCTData.MergeLiveInteropAttempts();

            if (Loops.HandleTransitionTo(self, next)) {
                // OnLeaveEnd mode intercepted the transition and scheduled a loop teleport back to Start
                return;
            }

            orig(self, next, direction);
        }

        private void OnLevelUpdate(On.Celeste.Level.orig_Update orig, Level self) {
            HandleHotkeys(self);
            Dashboard.Update(self);
            Loops.Update(Engine.DeltaTime, self);
            CCTData.Update(Engine.RawDeltaTime, self.Session?.Area, self.Session?.MapData);
            orig(self);
        }

        private static TextMenu.Option<TEnum> CreateEnumOption<TEnum>(string label, TEnum current, Action<TEnum> onChange) where TEnum : struct, Enum {
            var opt = new TextMenu.Option<TEnum>(label);
            foreach (TEnum val in Enum.GetValues<TEnum>()) {
                opt.Add(val.ToString(), val, EqualityComparer<TEnum>.Default.Equals(val, current));
            }
            opt.Change(onChange);
            return opt;
        }

        private static TextMenu.OnOff CreateBoolOption(string label, bool current, Action<bool> onChange) {
            var item = new TextMenu.OnOff(label, current);
            item.Change(onChange);
            return item;
        }

        private static TextMenu.Slider CreateIntSlider(string label, int min, int max, int current, Action<int> onChange) {
            var item = new TextMenu.Slider(label, i => i.ToString(), min, max, Math.Clamp(current, min, max));
            item.Change(onChange);
            return item;
        }

        public override void CreateModMenuSection(TextMenu menu, bool inGame, EventInstance snapshot) {
            // Header ("Room Loop & CCT Visualizer | v1.4.0")
            CreateModMenuSectionHeader(menu, inGame, snapshot);

            // Top-level quick toggle (mirrors Consistency Tracker's clean layout)
            menu.Add(CreateBoolOption(
                UiText.T("Loop Enabled", "启用自动循环传送"),
                Settings.LoopEnabled,
                v => { Settings.LoopEnabled = v; SaveSettings(); }));

            // ---------- SubMenu 1: Current Chapter Loop & Profiles (in-game) ----------
            if (inGame && Engine.Scene is Level lvl && lvl.Session != null) {
                AreaKey area = lvl.Session.Area;
                CCTData.ForceRefresh(area, lvl.Session.MapData);
                var cfg = Settings.GetOrCreateChapterConfig(CCTDataService.GetChapterUID(area));
                var active = Loops.GetActiveProfile(area, out int activeIdx, out var profiles);

                var loopProfileSub = new TextMenuExt.SubMenu(
                    UiText.T($"Loop Profiles ({profiles.Count})", $"循环分段管理 ({profiles.Count})"),
                    enterOnSelect: false);

                if (profiles.Count > 0) {
                    var profileOption = new TextMenu.Option<int>(UiText.T("Active Loop", "当前循环"));
                    for (int i = 0; i < profiles.Count; i++) {
                        var p = profiles[i];
                        string range = p.IsValid ? $"{p.StartRoom}->{p.EndRoom}" : UiText.T("unset", "未设置");
                        profileOption.Add($"{p.Label} ({range})", i, i == activeIdx);
                    }
                    profileOption.Change(idx => {
                        var currentProfiles = Loops.GetProfiles(area);
                        if (idx >= 0 && idx < currentProfiles.Count) {
                            Loops.SetActiveProfile(area, currentProfiles[idx].Id);
                        }
                    });
                    loopProfileSub.Add(profileOption);
                }

                loopProfileSub.Add(CreateBoolOption(
                    UiText.T("Enable Checkpoint Loops (Chapter)", "启用本章 Checkpoint 分段"),
                    cfg.EnableCheckpointLoops,
                    v => {
                        cfg.EnableCheckpointLoops = v;
                        if (!v && (cfg.ActiveProfileId?.StartsWith("cp:", StringComparison.OrdinalIgnoreCase) ?? false)) {
                            cfg.ActiveProfileId = "custom";
                        }
                        SaveSettings();
                    }));

                var genCpBtn = new TextMenu.Button(UiText.T("Generate & Save CP Loops", "一键生成并保存全部 CP 分段"));
                genCpBtn.Pressed(() => Loops.GenerateCheckpointSegments(area));
                loopProfileSub.Add(genCpBtn);

                var saveSegBtn = new TextMenu.Button(UiText.T("Save Current Loop as Segment", "将当前循环保存为新分段"));
                saveSegBtn.Pressed(() => {
                    int n = (cfg.SavedSegments?.Count ?? 0) + 1;
                    Loops.SaveCustomAsSegment(area, $"Seg-{n}");
                });
                loopProfileSub.Add(saveSegBtn);

                var clearCustomBtn = new TextMenu.Button(UiText.T("Clear CUSTOM Loop (Start/End)", "清除自定义循环（起终点）"));
                clearCustomBtn.Pressed(() => Loops.ClearRooms(area));
                loopProfileSub.Add(clearCustomBtn);

                menu.Add(loopProfileSub);
            }

            // ---------- SubMenu 2: Loop & Teleport Settings ----------
            var loopSub = new TextMenuExt.SubMenu(
                UiText.T("Loop & Teleport Settings", "循环与传送设置"),
                enterOnSelect: false);

            loopSub.Add(CreateEnumOption(
                UiText.T("Trigger Mode", "触发时机"),
                Settings.TriggerMode,
                v => { Settings.TriggerMode = v; SaveSettings(); }));
            loopSub.Add(CreateEnumOption(
                UiText.T("Death Respawn in Loop", "循环中死亡复活位置"),
                Settings.DeathRespawnMode,
                v => { Settings.DeathRespawnMode = v; SaveSettings(); }));
            loopSub.Add(CreateBoolOption(
                UiText.T("Auto-Teleport on Loop Set", "设置 Loop 后自动传到起点"),
                Settings.AutoTeleportOnLoopSet,
                v => { Settings.AutoTeleportOnLoopSet = v; SaveSettings(); }));
            loopSub.Add(CreateIntSlider(
                UiText.T("Teleport Delay (x0.1s)", "传送延迟 (0.1秒)"),
                0, 30, Settings.TeleportDelayTenths,
                v => { Settings.TeleportDelayTenths = v; SaveSettings(); }));
            loopSub.Add(CreateBoolOption(
                UiText.T("Screen Wipe on Teleport", "传送时黑幕转场"),
                Settings.UseScreenWipe,
                v => { Settings.UseScreenWipe = v; SaveSettings(); }));
            loopSub.Add(CreateBoolOption(
                UiText.T("Trigger on Debug Teleport", "调试传送也触发循环"),
                Settings.TriggerOnDebugTeleport,
                v => { Settings.TriggerOnDebugTeleport = v; SaveSettings(); }));
            loopSub.Add(CreateBoolOption(
                UiText.T("Loop on Crystal Heart", "吃心后继续循环（不退出）"),
                Settings.LoopOnHeartCollect,
                v => { Settings.LoopOnHeartCollect = v; SaveSettings(); }));
            loopSub.Add(CreateBoolOption(
                UiText.T("Use Fresh Loop Stats", "循环时重新生成实时统计"),
                Settings.PreferLoopSessionStats,
                v => { Settings.PreferLoopSessionStats = v; SaveSettings(); }));
            loopSub.Add(CreateBoolOption(
                UiText.T("Auto Checkpoint Loops (Global)", "全局启用 Checkpoint 分段"),
                Settings.EnableCheckpointLoopsGlobal,
                v => { Settings.EnableCheckpointLoopsGlobal = v; SaveSettings(); }));

            menu.Add(loopSub);

            // ---------- SubMenu 3: Streak Sound Settings ----------
            var streakSub = new TextMenuExt.SubMenu(
                UiText.T("Streak Alert Settings", "连续通过提示设置"),
                enterOnSelect: false);

            streakSub.Add(CreateBoolOption(
                UiText.T("Enable Streak Sound", "启用连续通过提示音效"),
                Settings.EnableStreakSound,
                v => { Settings.EnableStreakSound = v; SaveSettings(); }));
            streakSub.Add(CreateIntSlider(
                UiText.T("Streak Milestone", "连续通过目标次数"),
                1, 50, Settings.StreakMilestone,
                v => { Settings.StreakMilestone = v; SaveSettings(); }));
            streakSub.Add(CreateEnumOption(
                UiText.T("Repeat Mode", "音效触发方式"),
                Settings.StreakRepeatMode,
                v => { Settings.StreakRepeatMode = v; SaveSettings(); }));
            streakSub.Add(CreateEnumOption(
                UiText.T("Sound Effect", "提示音效类型"),
                Settings.StreakSound,
                v => { Settings.StreakSound = v; SaveSettings(); }));

            menu.Add(streakSub);

            // ---------- SubMenu 4: Mini HUD & Toast Settings ----------
            var hudSub = new TextMenuExt.SubMenu(
                UiText.T("Mini HUD & Toast Settings", "游戏内小窗口设置"),
                enterOnSelect: false);

            hudSub.Add(CreateBoolOption(
                UiText.T("Show Mini HUD", "显示迷你小窗口"),
                Settings.ShowMiniHud,
                v => { Settings.ShowMiniHud = v; SaveSettings(); Dashboard.TriggerMiniPreview(); }));

            TextMenu.Option<MiniHudAnchor> anchorOpt = null;
            TextMenu.Slider xSlider = null;
            TextMenu.Slider ySlider = null;
            bool syncingHudSliders = false;

            anchorOpt = CreateEnumOption(
                UiText.T("Mini HUD Anchor", "小窗口停靠位置"),
                Settings.MiniHudAnchor,
                v => {
                    Settings.MiniHudAnchor = v;
                    if (!syncingHudSliders && v != MiniHudAnchor.Custom) {
                        syncingHudSliders = true;
                        int px = v is MiniHudAnchor.TopLeft or MiniHudAnchor.BottomLeft ? 2 : 98;
                        int py = v is MiniHudAnchor.TopLeft or MiniHudAnchor.TopRight ? 2 : 98;
                        Settings.MiniHudPosXPercent = px;
                        Settings.MiniHudPosYPercent = py;
                        if (xSlider != null) xSlider.Index = px;
                        if (ySlider != null) ySlider.Index = py;
                        syncingHudSliders = false;
                    }
                    SaveSettings();
                    Dashboard.TriggerMiniPreview();
                });

            xSlider = CreateIntSlider(
                UiText.T("Mini HUD X (%)", "小窗口横向位置 (%)"),
                0, 100, Settings.MiniHudPosXPercent,
                v => {
                    Settings.MiniHudPosXPercent = v;
                    if (!syncingHudSliders && Settings.MiniHudAnchor != MiniHudAnchor.Custom) {
                        syncingHudSliders = true;
                        Settings.MiniHudAnchor = MiniHudAnchor.Custom;
                        if (anchorOpt != null) anchorOpt.Index = (int)MiniHudAnchor.Custom;
                        syncingHudSliders = false;
                    }
                    SaveSettings();
                    Dashboard.TriggerMiniPreview();
                });

            ySlider = CreateIntSlider(
                UiText.T("Mini HUD Y (%)", "小窗口纵向位置 (%)"),
                0, 100, Settings.MiniHudPosYPercent,
                v => {
                    Settings.MiniHudPosYPercent = v;
                    if (!syncingHudSliders && Settings.MiniHudAnchor != MiniHudAnchor.Custom) {
                        syncingHudSliders = true;
                        Settings.MiniHudAnchor = MiniHudAnchor.Custom;
                        if (anchorOpt != null) anchorOpt.Index = (int)MiniHudAnchor.Custom;
                        syncingHudSliders = false;
                    }
                    SaveSettings();
                    Dashboard.TriggerMiniPreview();
                });

            hudSub.Add(anchorOpt);
            hudSub.Add(xSlider);
            hudSub.Add(ySlider);
            hudSub.Add(CreateIntSlider(
                UiText.T("Mini HUD Scale (%)", "小窗口缩放 (%)"),
                60, 150, Settings.MiniHudScalePercent,
                v => { Settings.MiniHudScalePercent = v; SaveSettings(); Dashboard.TriggerMiniPreview(); }));
            hudSub.Add(CreateEnumOption(
                UiText.T("Time Display Format", "时间显示格式"),
                Settings.TimeFormat,
                v => { Settings.TimeFormat = v; SaveSettings(); }));
            hudSub.Add(CreateBoolOption(
                UiText.T("Show Loop Toast", "显示顶部提示条"),
                Settings.ShowLoopToast,
                v => { Settings.ShowLoopToast = v; SaveSettings(); }));
            hudSub.Add(CreateIntSlider(
                UiText.T("Toast Duration (x0.1s)", "提示条停留时长 (0.1秒)"),
                5, 100, Settings.ToastDurationTenths,
                v => { Settings.ToastDurationTenths = v; SaveSettings(); }));

            menu.Add(hudSub);

            // ---------- SubMenu 5: Charts, Heatmap & Language ----------
            var vizSub = new TextMenuExt.SubMenu(
                UiText.T("Charts, Heatmap & Language", "图表、热力图与语言"),
                enterOnSelect: false);

            vizSub.Add(CreateEnumOption(
                UiText.T("UI Display Language", "显示界面语言"),
                Settings.UiLanguage,
                v => { Settings.UiLanguage = v; SaveSettings(); }));
            vizSub.Add(CreateBoolOption(
                UiText.T("Show CCT Heatmap in F6", "F6 调试地图显示热力图"),
                Settings.ShowDebugMapCCT,
                v => { Settings.ShowDebugMapCCT = v; SaveSettings(); }));
            vizSub.Add(CreateEnumOption(
                UiText.T("Consistency Rate Window", "通过率统计窗口"),
                Settings.RateWindow,
                v => { Settings.RateWindow = v; SaveSettings(); }));
            vizSub.Add(CreateEnumOption(
                UiText.T("Dashboard Room Scope", "图表房间范围"),
                Settings.DataScope,
                v => { Settings.DataScope = v; SaveSettings(); }));
            vizSub.Add(CreateEnumOption(
                UiText.T("Dashboard View Mode", "图表视图模式"),
                Settings.ViewMode,
                v => { Settings.ViewMode = v; SaveSettings(); }));
            vizSub.Add(CreateBoolOption(
                UiText.T("Show KPI Cards", "显示 KPI 卡片"),
                Settings.ShowKpiCards,
                v => { Settings.ShowKpiCards = v; SaveSettings(); }));
            vizSub.Add(CreateBoolOption(
                UiText.T("Show Attempt Matrix", "显示尝试矩阵"),
                Settings.ShowAttemptMatrix,
                v => { Settings.ShowAttemptMatrix = v; SaveSettings(); }));
            vizSub.Add(CreateBoolOption(
                UiText.T("Show Room Detail", "显示单房详情与趋势"),
                Settings.ShowRoomDetail,
                v => { Settings.ShowRoomDetail = v; SaveSettings(); }));
            vizSub.Add(CreateBoolOption(
                UiText.T("Show History Chart", "显示历史曲线"),
                Settings.ShowSessionHistory,
                v => { Settings.ShowSessionHistory = v; SaveSettings(); }));

            menu.Add(vizSub);

            // ---------- Native Key Bindings Page ----------
            CreateModMenuSectionKeyBindings(menu, inGame, snapshot);
        }

        private bool isHandlingHotkeys;

        private void HandleHotkeys(Level level) {
            if (isHandlingHotkeys) return;
            isHandlingHotkeys = true;
            try {
                if (Settings.ToggleDashboardKey != null && Settings.ToggleDashboardKey.Pressed) {
                    Settings.ToggleDashboardKey.ConsumePress();
                    Dashboard.Toggle();
                }
                if (Settings.CycleDashboardViewKey != null && Settings.CycleDashboardViewKey.Pressed) {
                    Settings.CycleDashboardViewKey.ConsumePress();
                    Dashboard.CycleViewMode();
                }
                if (Settings.MarkCurrentRoomKey != null && Settings.MarkCurrentRoomKey.Pressed) {
                    Settings.MarkCurrentRoomKey.ConsumePress();
                    Loops.PickRoomSingleButton(level.Session.Area, level.Session.Level);
                }
                if (Settings.ToggleDebugHeatmapKey != null && Settings.ToggleDebugHeatmapKey.Pressed) {
                    Settings.ToggleDebugHeatmapKey.ConsumePress();
                    Settings.ShowDebugMapCCT = !Settings.ShowDebugMapCCT;
                    SaveSettings();
                    Loops.ShowToast($"Debug CCT Heatmap: {(Settings.ShowDebugMapCCT ? "ON" : "OFF")}", Color.Cyan);
                }
                if (Settings.PrevProfileKey != null && Settings.PrevProfileKey.Pressed) {
                    Settings.PrevProfileKey.ConsumePress();
                    Loops.CycleProfile(level.Session.Area, -1);
                }
                if (Settings.NextProfileKey != null && Settings.NextProfileKey.Pressed) {
                    Settings.NextProfileKey.ConsumePress();
                    Loops.CycleProfile(level.Session.Area, +1);
                }
                if (Settings.ToggleLoopKey != null && Settings.ToggleLoopKey.Pressed) {
                    Settings.ToggleLoopKey.ConsumePress();
                    Settings.LoopEnabled = !Settings.LoopEnabled;
                    SaveSettings();
                    Loops.ShowToast($"Loop: {(Settings.LoopEnabled ? "ON" : "OFF")}", Settings.LoopEnabled ? Color.LightGreen : Color.Orange);
                }
                if (Settings.ToggleDeathRespawnKey != null && Settings.ToggleDeathRespawnKey.Pressed) {
                    Settings.ToggleDeathRespawnKey.ConsumePress();
                    Loops.ToggleDeathRespawnMode();
                }
                if (Settings.RefreshCCTKey != null && Settings.RefreshCCTKey.Pressed) {
                    Settings.RefreshCCTKey.ConsumePress();
                    CCTData.ForceRefresh(level.Session.Area, level.Session.MapData);
                    Loops.ShowToast($"CCT refreshed ({CCTData.DataSourceLabel})", Color.Cyan);
                }
                if (Settings.CycleWindowKey != null && Settings.CycleWindowKey.Pressed) {
                    Settings.CycleWindowKey.ConsumePress();
                    Settings.RateWindow = Settings.RateWindow switch {
                        RateWindow.Last5 => RateWindow.Last10,
                        RateWindow.Last10 => RateWindow.Last20,
                        RateWindow.Last20 => RateWindow.All,
                        _ => RateWindow.Last5
                    };
                    SaveSettings();
                    Loops.ShowToast($"CCT Window: {DebugMapOverlay.WindowLabel(Settings.RateWindow)}", new Color(130, 205, 255));
                }
                if (Settings.CycleScopeKey != null && Settings.CycleScopeKey.Pressed) {
                    Settings.CycleScopeKey.ConsumePress();
                    Dashboard.CycleScope();
                }
                if (Settings.CycleTimeFormatKey != null && Settings.CycleTimeFormatKey.Pressed) {
                    Settings.CycleTimeFormatKey.ConsumePress();
                    Dashboard.CycleTimeFormat();
                }
                if (Settings.ToggleKpiKey != null && Settings.ToggleKpiKey.Pressed) {
                    Settings.ToggleKpiKey.ConsumePress();
                    Settings.ShowKpiCards = !Settings.ShowKpiCards;
                    SaveSettings();
                    Loops.ShowToast($"KPI Cards: {(Settings.ShowKpiCards ? "ON" : "OFF")}", Color.LightSkyBlue);
                }
                if (Settings.ToggleMatrixKey != null && Settings.ToggleMatrixKey.Pressed) {
                    Settings.ToggleMatrixKey.ConsumePress();
                    Settings.ShowAttemptMatrix = !Settings.ShowAttemptMatrix;
                    SaveSettings();
                    Loops.ShowToast($"Attempt Matrix: {(Settings.ShowAttemptMatrix ? "ON" : "OFF")}", Color.LightSkyBlue);
                }
                if (Settings.ToggleDetailKey != null && Settings.ToggleDetailKey.Pressed) {
                    Settings.ToggleDetailKey.ConsumePress();
                    Settings.ShowRoomDetail = !Settings.ShowRoomDetail;
                    SaveSettings();
                    Loops.ShowToast($"Room Detail: {(Settings.ShowRoomDetail ? "ON" : "OFF")}", Color.LightSkyBlue);
                }
                if (Settings.ToggleMiniHudKey != null && Settings.ToggleMiniHudKey.Pressed) {
                    Settings.ToggleMiniHudKey.ConsumePress();
                    Settings.ShowMiniHud = !Settings.ShowMiniHud;
                    SaveSettings();
                    Loops.ShowToast($"Mini HUD: {(Settings.ShowMiniHud ? "ON" : "OFF")}", Color.LightSkyBlue);
                }
                if (Settings.ResetLoopStatsKey != null && Settings.ResetLoopStatsKey.Pressed) {
                    Settings.ResetLoopStatsKey.ConsumePress();
                    Loops.ResetStats();
                }
            } finally {
                isHandlingHotkeys = false;
            }
        }

        private void OnLevelRender(On.Celeste.Level.orig_Render orig, Level self) {
            orig(self);
            Dashboard.Render(self);
        }
    }
}
