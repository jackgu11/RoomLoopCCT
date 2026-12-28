using System;
using System.Collections.Generic;
using Celeste.Mod.RoomLoopCCT.Data;
using Celeste.Mod.RoomLoopCCT.Features;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Monocle;

namespace Celeste.Mod.RoomLoopCCT.UI {
    /// <summary>
    /// Renders:
    /// 1) Loop toast notifications
    /// 2) Movable/draggable Mini CCT HUD strip (#a-b counter, clear/death rate, attempts)
    /// 3) Customizable CCT / Loop Session Visualization Dashboard:
    ///    - Automatically switches to fresh Loop Session stats when a loop is active (if PreferLoopSessionStats is on)
    ///    - Full EN / ZH localization via UiText
    ///    - Zero-overlap Rolling-5 Pass Rate & History charts (titles drawn above plot areas)
    /// </summary>
    public class CCTDashboardRenderer {
        private const float VirtualW = 1920f;
        private const float VirtualH = 1080f;
        private const int MaxVisibleBars = 24;
        private const float BaseMiniW = 400f;
        private const float BaseMiniH = 118f;

        public bool IsOpen { get; private set; }
        private int scrollOffset;
        private string selectedRoomName;
        private int lastWheel;

        private bool isDraggingMini;
        private Vector2 miniDragOffset;
        private float miniPreviewTimer;

        public void TriggerMiniPreview(float seconds = 2.2f) {
            miniPreviewTimer = Math.Max(miniPreviewTimer, seconds);
        }

        private CCTDataService CCT => RoomLoopCCTModule.CCTData;
        private LoopManager Loops => RoomLoopCCTModule.Loops;
        private RoomLoopCCTSettings Settings => RoomLoopCCTModule.Settings;

        public void Toggle() {
            IsOpen = !IsOpen;
            if (IsOpen && Engine.Scene is Level lvl) {
                CCT.ForceRefresh(lvl.Session.Area, lvl.Session.MapData);
                selectedRoomName = lvl.Session.Level;
                AutoScrollToRoom(lvl);
            }
        }

        public void Open() {
            if (!IsOpen) Toggle();
        }

        public void Close() {
            IsOpen = false;
        }

        public void CycleViewMode() {
            Settings.ViewMode = Settings.ViewMode switch {
                DashboardViewMode.Full => DashboardViewMode.KpiAndBars,
                DashboardViewMode.KpiAndBars => DashboardViewMode.BarOnly,
                DashboardViewMode.BarOnly => DashboardViewMode.MatrixOnly,
                DashboardViewMode.MatrixOnly => DashboardViewMode.DetailOnly,
                _ => DashboardViewMode.Full
            };
            RoomLoopCCTModule.Instance.SaveSettings();
            Loops.ShowToast(UiText.T($"Chart View: {ViewModeLabel(Settings.ViewMode)}", $"图表视图: {ViewModeLabel(Settings.ViewMode)}"), new Color(130, 210, 255), 1.6f);
        }

        public void CycleScope() {
            Settings.DataScope = Settings.DataScope switch {
                DashboardScope.Auto => DashboardScope.Segment,
                DashboardScope.Segment => DashboardScope.All,
                DashboardScope.All => DashboardScope.Range,
                _ => DashboardScope.Auto
            };
            scrollOffset = 0;
            RoomLoopCCTModule.Instance.SaveSettings();
            Loops.ShowToast(UiText.T($"Chart Scope: {Settings.DataScope}", $"图表范围: {Settings.DataScope}"), new Color(165, 225, 130), 1.6f);
        }

        public void CycleTimeFormat() {
            Settings.TimeFormat = Settings.TimeFormat switch {
                TimeDisplayFormat.Auto => TimeDisplayFormat.Seconds,
                TimeDisplayFormat.Seconds => TimeDisplayFormat.MinutesSeconds,
                TimeDisplayFormat.MinutesSeconds => TimeDisplayFormat.HoursMinutesSeconds,
                TimeDisplayFormat.HoursMinutesSeconds => TimeDisplayFormat.Hidden,
                _ => TimeDisplayFormat.Auto
            };
            RoomLoopCCTModule.Instance.SaveSettings();
            Loops.ShowToast(UiText.T($"Time Format: {Settings.TimeFormat}", $"时间格式: {Settings.TimeFormat}"), new Color(255, 215, 110), 1.5f);
        }

        public static string ViewModeLabel(DashboardViewMode mode) => mode switch {
            DashboardViewMode.Full => UiText.T("FULL", "完整"),
            DashboardViewMode.KpiAndBars => UiText.T("KPI+BAR", "简洁"),
            DashboardViewMode.BarOnly => UiText.T("BAR ONLY", "纯柱状图"),
            DashboardViewMode.MatrixOnly => UiText.T("MATRIX", "纯矩阵"),
            DashboardViewMode.DetailOnly => UiText.T("DETAIL", "纯详情"),
            _ => UiText.T("FULL", "完整")
        };

        public void Update(Level level) {
            if (level == null) return;

            UpdateMiniHudDrag(level);

            if (!IsOpen) return;

            var kb = MInput.Keyboard;
            if (kb.Pressed(Keys.Escape)) {
                IsOpen = false;
                return;
            }
            if (kb.Pressed(Keys.Right)) scrollOffset += 4;
            if (kb.Pressed(Keys.Left)) scrollOffset = Math.Max(0, scrollOffset - 4);
            if (kb.Pressed(Keys.A)) CycleScope();
            if (kb.Pressed(Keys.R)) {
                CCT.ForceRefresh(level.Session.Area, level.Session.MapData);
                Loops.ShowToast(UiText.T("CCT data refreshed", "CCT 数据已刷新"), Color.Cyan, 1.5f);
            }

            int wheel = MInput.Mouse.Wheel;
            int wheelDelta = wheel - lastWheel;
            lastWheel = wheel;
            if (wheelDelta != 0) {
                scrollOffset = Math.Max(0, scrollOffset - Math.Sign(wheelDelta) * 2);
            }
        }

        private void UpdateMiniHudDrag(Level level) {
            bool altHeld = MInput.Keyboard.Check(Keys.LeftAlt) || MInput.Keyboard.Check(Keys.RightAlt);
            bool canDrag = Settings.ShowMiniHud && !IsOpen && (altHeld || level.Paused);

            if (!canDrag) {
                if (isDraggingMini) {
                    isDraggingMini = false;
                    RoomLoopCCTModule.Instance.SaveSettings();
                }
                return;
            }

            Vector2 mouseHud = GetMouseHudPosition();
            Rectangle rect = GetMiniHudRect(out _);

            if (!isDraggingMini && MInput.Mouse.PressedLeftButton && rect.Contains((int)mouseHud.X, (int)mouseHud.Y)) {
                isDraggingMini = true;
                miniDragOffset = mouseHud - new Vector2(rect.X, rect.Y);
            }

            if (isDraggingMini) {
                if (MInput.Mouse.CheckLeftButton) {
                    float maxX = Math.Max(1f, VirtualW - rect.Width);
                    float maxY = Math.Max(1f, VirtualH - rect.Height);
                    float newX = Math.Clamp(mouseHud.X - miniDragOffset.X, 0f, maxX);
                    float newY = Math.Clamp(mouseHud.Y - miniDragOffset.Y, 0f, maxY);

                    Settings.MiniHudAnchor = MiniHudAnchor.Custom;
                    Settings.MiniHudPosXPercent = (int)Math.Round(newX / maxX * 100f);
                    Settings.MiniHudPosYPercent = (int)Math.Round(newY / maxY * 100f);
                } else {
                    isDraggingMini = false;
                    RoomLoopCCTModule.Instance.SaveSettings();
                    Loops.ShowToast(UiText.T($"Mini HUD saved ({Settings.MiniHudPosXPercent}%, {Settings.MiniHudPosYPercent}%)", $"小窗口位置已保存 ({Settings.MiniHudPosXPercent}%, {Settings.MiniHudPosYPercent}%)"), Color.Cyan, 1.5f);
                }
            }
        }

        private Rectangle GetMiniHudRect(out float scale) {
            scale = Math.Clamp(Settings.MiniHudScalePercent / 100f, 0.6f, 1.5f);
            float w = BaseMiniW * scale;
            float h = BaseMiniH * scale;
            float pad = 22f;

            float x, y;
            switch (Settings.MiniHudAnchor) {
                case MiniHudAnchor.TopLeft:
                    x = pad; y = pad; break;
                case MiniHudAnchor.BottomLeft:
                    x = pad; y = VirtualH - h - pad; break;
                case MiniHudAnchor.BottomRight:
                    x = VirtualW - w - pad; y = VirtualH - h - pad; break;
                case MiniHudAnchor.Custom:
                    float maxX = Math.Max(0f, VirtualW - w);
                    float maxY = Math.Max(0f, VirtualH - h);
                    x = maxX * (Math.Clamp(Settings.MiniHudPosXPercent, 0, 100) / 100f);
                    y = maxY * (Math.Clamp(Settings.MiniHudPosYPercent, 0, 100) / 100f);
                    break;
                default:
                    x = VirtualW - w - pad; y = pad; break;
            }

            return new Rectangle((int)x, (int)y, (int)w, (int)h);
        }

        private void AutoScrollToRoom(Level level) {
            var rooms = GetDisplayedRooms(level, out _, out _, out _);
            int idx = rooms.FindIndex(r => string.Equals(r.RoomName, level.Session.Level, StringComparison.OrdinalIgnoreCase));
            scrollOffset = idx >= MaxVisibleBars ? Math.Max(0, idx - MaxVisibleBars / 2) : 0;
        }

        private List<RoomViewData> GetDisplayedRooms(Level level, out LoopProfile activeProfile, out string scopeLabel, out bool usingLoopSession) {
            activeProfile = Loops.GetActiveProfile(level.Session.Area, out _, out _);
            var cctRooms = CCT.GetRoomsForScope(Settings.DataScope, activeProfile?.StartRoom, activeProfile?.EndRoom, out scopeLabel, out _, out _, out _);

            usingLoopSession = Settings.PreferLoopSessionStats
                               && activeProfile != null
                               && activeProfile.IsValid
                               && Settings.DataScope is DashboardScope.Auto or DashboardScope.Range;

            if (usingLoopSession) {
                var orderedNames = new List<string>(cctRooms.Count);
                foreach (var r in cctRooms) orderedNames.Add(r.RoomName);
                if (orderedNames.Count == 0) {
                    orderedNames.Add(activeProfile.StartRoom);
                    if (!string.Equals(activeProfile.StartRoom, activeProfile.EndRoom, StringComparison.OrdinalIgnoreCase)) {
                        orderedNames.Add(activeProfile.EndRoom);
                    }
                }
                scopeLabel = UiText.T($"LOOP ({orderedNames.Count})", $"循环 ({orderedNames.Count})");
                return Loops.Session.BuildViewRooms(orderedNames);
            }

            return cctRooms;
        }

        public void Render(Level level) {
            if (level == null) return;

            if (miniPreviewTimer > 0f) {
                miniPreviewTimer = Math.Max(0f, miniPreviewTimer - Engine.RawDeltaTime);
            }

            bool altHeld = MInput.Keyboard.Check(Keys.LeftAlt) || MInput.Keyboard.Check(Keys.RightAlt);
            bool drawMini = Settings.ShowMiniHud && !IsOpen && (!level.Paused || altHeld || isDraggingMini || miniPreviewTimer > 0f);
            bool drawToast = Loops.ToastTimer > 0f && !string.IsNullOrEmpty(Loops.ToastMessage);
            if (!IsOpen && !drawMini && !drawToast) return;

            Draw.SpriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, Engine.ScreenMatrix);
            try {
                if (drawMini) DrawMiniHud(level, altHeld || level.Paused || isDraggingMini);
                if (IsOpen) DrawFullDashboard(level);
                if (drawToast) DrawToast();
            } finally {
                Draw.SpriteBatch.End();
            }
        }

        private void DrawToast() {
            float alpha = Math.Clamp(Loops.ToastTimer / 0.45f, 0f, 1f);
            string msg = Loops.ToastMessage;
            Vector2 sz = UiText.Measure(msg) * 0.48f;
            float w = sz.X + 42f;
            float h = sz.Y + 18f;
            float x = (VirtualW - w) * 0.5f;
            float y = 26f;

            Draw.Rect(x, y, w, h, new Color(12, 16, 26) * (0.92f * alpha));
            DrawBorder(x, y, w, h, Loops.ToastColor * (0.9f * alpha), 2.5f);
            UiText.Draw(msg, new Vector2(VirtualW * 0.5f, y + h * 0.5f), new Vector2(0.5f, 0.5f), Vector2.One * 0.48f, Loops.ToastColor * alpha);
        }

        private static string FormatRoomPosition(List<RoomViewData> rooms, string currentRoom) {
            int total = rooms?.Count ?? 0;
            if (total <= 0) return "0/0";
            int idx = rooms.FindIndex(r => string.Equals(r.RoomName, currentRoom, StringComparison.OrdinalIgnoreCase));
            return idx >= 0 ? $"{idx + 1}/{total}" : $"--/{total}";
        }

        private List<RoomViewData> GetActiveLoopRooms(LoopProfile activeProfile) {
            if (activeProfile == null || !activeProfile.IsValid) return null;
            var sliced = CCT.GetRoomsForRange(activeProfile.StartRoom, activeProfile.EndRoom, out int sIdx, out int eIdx);
            if (sIdx >= 0 && eIdx >= 0) return sliced;
            return null;
        }

        private void DrawMiniHud(Level level, bool dragHint) {
            var active = Loops.GetActiveProfile(level.Session.Area, out _, out _);
            var loopSlice = GetActiveLoopRooms(active);
            var rooms = GetDisplayedRooms(level, out _, out string scopeLabel, out bool isLoopMode);

            // Mini HUD always prioritizes the active CP / Loop room list for (a/b) and clear rate
            bool hasLoopSlice = loopSlice != null && loopSlice.Count > 0;
            bool miniUseLoopStats = isLoopMode || (Settings.PreferLoopSessionStats && active != null && active.IsValid);
            var posRooms = hasLoopSlice ? loopSlice : rooms;
            List<RoomViewData> miniStatRooms = rooms;
            string miniScopeLabel = scopeLabel;
            if (hasLoopSlice) {
                miniScopeLabel = active.Label;
                if (miniUseLoopStats) {
                    var names = new List<string>(loopSlice.Count);
                    foreach (var r in loopSlice) names.Add(r.RoomName);
                    miniStatRooms = Loops.Session.BuildViewRooms(names);
                } else {
                    miniStatRooms = loopSlice;
                }
            } else if (miniUseLoopStats) {
                var names = new List<string>(rooms.Count);
                foreach (var r in rooms) names.Add(r.RoomName);
                miniStatRooms = Loops.Session.BuildViewRooms(names);
            }

            var summary = CCTDataService.ComputeSummary(miniStatRooms, Settings.RateWindow);
            string curRoom = level.Session.Level;

            RoomViewData curData = null;
            if (miniUseLoopStats) Loops.Session.TryGetRoomView(curRoom, out curData);
            else CCT.TryGetRoom(curRoom, out curData);

            float curRate = curData != null ? curData.GetRate(Settings.RateWindow) : -1f;

            Rectangle rect = GetMiniHudRect(out float s);
            float x = rect.X;
            float y = rect.Y;
            float w = rect.Width;
            float h = rect.Height;

            Draw.Rect(x, y, w, h, new Color(10, 14, 24) * (isDraggingMini ? 0.90f : 0.78f));
            Color borderCol = isDraggingMini ? Color.Gold : (dragHint ? Color.Cyan * 0.85f : new Color(90, 175, 240) * 0.55f);
            DrawBorder(x, y, w, h, borderCol, isDraggingMini ? 3f : 2f);

            string pLabel = active != null ? active.Label : "CUSTOM";
            string loopTag = (active != null && active.IsValid)
                ? $"{Loops.LoopTag} {Truncate(pLabel, 11)} ({(Settings.LoopEnabled ? UiText.T("ON", "开") : UiText.T("OFF", "关"))})"
                : $"{Truncate(pLabel, 12)} {UiText.T("(UNSET)", "(未设置)")}";
            Color loopCol = (Settings.LoopEnabled && active != null && active.IsValid)
                ? new Color(85, 235, 145)
                : Color.LightGray;

            UiText.Draw(loopTag, new Vector2(x + 14f * s, y + 10f * s), Vector2.Zero, Vector2.One * (0.33f * s), loopCol);

            if (Settings.TimeFormat != TimeDisplayFormat.Hidden) {
                string timerText = CCTDataService.FormatSeconds(Loops.CurrentLoopSeconds, Settings.TimeFormat);
                UiText.Draw(timerText, new Vector2(x + w - 14f * s, y + 10f * s), new Vector2(1f, 0f), Vector2.One * (0.33f * s), Color.White);
            }

            string win = DebugMapOverlay.WindowLabel(Settings.RateWindow);
            string clearLbl = UiText.T($"{Truncate(miniScopeLabel, 11)} {win}: {CCTDataService.FormatRate(summary.ClearChance)}",
                                       $"{Truncate(miniScopeLabel, 10)} {win}通关: {CCTDataService.FormatRate(summary.ClearChance)}");
            UiText.Draw(clearLbl, new Vector2(x + 14f * s, y + 38f * s), Vector2.Zero, Vector2.One * (0.31f * s), DebugMapOverlay.GetRateColor(summary.ClearChance));

            string posTag = FormatRoomPosition(posRooms, curRoom);
            string roomLine = curRate >= 0f
                ? UiText.T($"Room {curRoom} ({posTag}) Pass: {CCTDataService.FormatRate(curRate)}",
                           $"房间 {curRoom} ({posTag}) 通过率: {CCTDataService.FormatRate(curRate)}")
                : UiText.T($"Room {curRoom} ({posTag}): --", $"房间 {curRoom} ({posTag}): --");
            UiText.Draw(roomLine, new Vector2(x + 14f * s, y + 64f * s), Vector2.Zero, Vector2.One * (0.29f * s), Color.White * 0.92f);

            float dotX = x + 14f * s;
            float dotY = y + 94f * s;
            if (curData?.Attempts != null && curData.Attempts.Count > 0) {
                int count = Math.Min(12, curData.Attempts.Count);
                int start = curData.Attempts.Count - count;
                for (int i = 0; i < count; i++) {
                    bool ok = curData.Attempts[start + i];
                    Draw.Rect(dotX + i * 18f * s, dotY, 13f * s, 11f * s, ok ? new Color(65, 225, 125) : new Color(240, 75, 85));
                }
            } else {
                UiText.Draw(UiText.T("No attempts yet", "暂无尝试记录"), new Vector2(dotX, dotY - 4f * s), Vector2.Zero, Vector2.One * (0.27f * s), Color.Gray);
            }

            string rightHint = dragHint ? UiText.T("DRAG TO MOVE", "拖动移动") : "[F8]";
            UiText.Draw(rightHint, new Vector2(x + w - 14f * s, dotY - 4f * s), new Vector2(1f, 0f), Vector2.One * (0.27f * s), dragHint ? Color.Gold : new Color(140, 200, 255));
        }

        private void DrawFullDashboard(Level level) {
            DashboardViewMode mode = Settings.ViewMode;
            bool showKpi = mode is DashboardViewMode.Full or DashboardViewMode.KpiAndBars && Settings.ShowKpiCards;
            bool showBars = mode is DashboardViewMode.Full or DashboardViewMode.KpiAndBars or DashboardViewMode.BarOnly;
            bool showMatrix = (mode == DashboardViewMode.MatrixOnly) || (mode == DashboardViewMode.Full && Settings.ShowAttemptMatrix);
            bool showDetail = (mode == DashboardViewMode.DetailOnly) || (mode == DashboardViewMode.Full && Settings.ShowRoomDetail);

            float dimAlpha = mode == DashboardViewMode.BarOnly ? 0.42f : 0.62f;
            Draw.Rect(0f, 0f, VirtualW, VirtualH, Color.Black * dimAlpha);

            float px = 70f;
            float py = mode == DashboardViewMode.BarOnly ? 220f : 54f;
            float pw = VirtualW - 140f;
            float ph = mode == DashboardViewMode.BarOnly ? 600f : (mode == DashboardViewMode.KpiAndBars ? 620f : VirtualH - 108f);

            Draw.Rect(px, py, pw, ph, new Color(14, 18, 28) * 0.96f);
            DrawBorder(px, py, pw, ph, new Color(95, 175, 250) * 0.72f, 3f);

            var rooms = GetDisplayedRooms(level, out var active, out string scopeLabel, out bool isLoopMode);
            var summary = CCTDataService.ComputeSummary(rooms, Settings.RateWindow);
            string win = DebugMapOverlay.WindowLabel(Settings.RateWindow);

            // ---------- Header ----------
            string title = UiText.T(
                $"CCT VISUALIZER  -  {CCT.ChapterDisplayName}",
                $"CCT 可视化面板  -  {CCT.ChapterDisplayName}");
            UiText.Draw(title, new Vector2(px + 28f, py + 20f), Vector2.Zero, Vector2.One * 0.54f, Color.White);

            string bestStr = (Loops.BestLoopSeconds > 0 && Settings.TimeFormat != TimeDisplayFormat.Hidden)
                ? UiText.T($"  |  Best: {CCTDataService.FormatSeconds(Loops.BestLoopSeconds, Settings.TimeFormat)}",
                           $"  |  最佳: {CCTDataService.FormatSeconds(Loops.BestLoopSeconds, Settings.TimeFormat)}")
                : "";
            var loopSlice = GetActiveLoopRooms(active);
            string posTag = FormatRoomPosition(loopSlice != null && loopSlice.Count > 0 ? loopSlice : rooms, level.Session.Level);
            string pickKey = DebugMapOverlay.KeyLabel(Settings.DebugPickRoomKey, "G");
            string rangeText = (active != null && active.IsValid)
                ? UiText.T($"[{active.Label}] {active.StartRoom} -> {active.EndRoom} ({posTag})  |  Loop {Loops.LoopTag} ({(Settings.LoopEnabled ? "ON" : "OFF")}){bestStr}",
                           $"[{active.Label}] {active.StartRoom} -> {active.EndRoom} ({posTag})  |  循环 {Loops.LoopTag} ({(Settings.LoopEnabled ? "开" : "关")}){bestStr}")
                : UiText.T($"[{active?.Label ?? "CUSTOM"}] ({posTag}) Not set (F6: press [{pickKey}] on Start then End)",
                           $"[{active?.Label ?? "CUSTOM"}] ({posTag}) 未设置（F6 调试地图按 [{pickKey}] 依次选起点和终点）");
            UiText.Draw(rangeText, new Vector2(px + 28f, py + 58f), Vector2.Zero, Vector2.One * 0.33f, new Color(165, 215, 255));

            // Badges top right
            float badgeX = px + pw - 28f;
            string sourceBadge = isLoopMode ? UiText.T("LOOP LIVE", "循环实时数据") : CCT.DataSourceLabel;
            badgeX = DrawBadge(badgeX, py + 22f, sourceBadge, isLoopMode ? new Color(220, 145, 40) : (CCT.HasAnyStatsFile ? new Color(55, 175, 115) : new Color(120, 100, 60)));
            badgeX = DrawBadge(badgeX - 12f, py + 22f, $"{UiText.T("WIN", "窗口")}: {win}", new Color(65, 130, 210));
            badgeX = DrawBadge(badgeX - 12f, py + 22f, scopeLabel, new Color(95, 95, 180));
            DrawBadge(badgeX - 12f, py + 22f, $"{UiText.T("VIEW", "视图")}: {ViewModeLabel(mode)}", new Color(180, 120, 55));

            float contentX = px + 28f;
            float contentW = pw - 56f;
            float curY = py + 96f;
            float footerH = 48f;
            float remainingH = (py + ph - footerH) - curY;

            // ---------- KPI Summary Cards ----------
            if (showKpi) {
                float kpiH = 92f;
                float gap = 18f;
                float kpiW = (contentW - gap * 4f) / 5f;

                if (isLoopMode) {
                    float passRate = Loops.Session.OverallPassRate;
                    DrawKpiCard(contentX + (kpiW + gap) * 0, curY, kpiW, kpiH,
                        UiText.T($"CLEAR CHANCE ({win})", $"区间通关率 ({win})"),
                        CCTDataService.FormatRate(summary.ClearChance),
                        DebugMapOverlay.GetRateColor(summary.ClearChance),
                        UiText.T($"{summary.RoomsWithData}/{summary.TotalRooms} tracked", $"已记录 {summary.RoomsWithData}/{summary.TotalRooms} 房"));

                    DrawKpiCard(contentX + (kpiW + gap) * 1, curY, kpiW, kpiH,
                        UiText.T("LOOP PASS RATE", "循环通过率"),
                        CCTDataService.FormatRate(passRate),
                        DebugMapOverlay.GetRateColor(passRate),
                        UiText.T($"{Loops.Session.CompletedLoops} clears / {Loops.Session.TotalDeaths} deaths", $"{Loops.Session.CompletedLoops} 通 / {Loops.Session.TotalDeaths} 死"));

                    DrawKpiCard(contentX + (kpiW + gap) * 2, curY, kpiW, kpiH,
                        UiText.T("LOOP STREAK", "连续通过次数"),
                        $"{Loops.Session.FullLoopStreak}",
                        new Color(255, 220, 80),
                        UiText.T($"Best: {Loops.Session.BestFullLoopStreak}  |  Sfx: x{Settings.StreakMilestone}", $"最佳: {Loops.Session.BestFullLoopStreak}  |  提示: x{Settings.StreakMilestone}"));

                    DrawKpiCard(contentX + (kpiW + gap) * 3, curY, kpiW, kpiH,
                        UiText.T("WEAKEST (CHOKE)", "最薄弱房间"),
                        summary.WeakestRoom != null ? summary.WeakestRoom.RoomName : "--",
                        DebugMapOverlay.GetRateColor(summary.WeakestRate),
                        summary.WeakestRoom != null ? CCTDataService.FormatRate(summary.WeakestRate) : UiText.T("No data", "暂无数据"));

                    bool hideTime = Settings.TimeFormat == TimeDisplayFormat.Hidden;
                    DrawKpiCard(contentX + (kpiW + gap) * 4, curY, kpiW, kpiH,
                        UiText.T("LOOP TIME", "本次循环耗时"),
                        hideTime ? UiText.T("HIDDEN", "已隐藏") : CCTDataService.FormatTicks(summary.TotalTimeTicks, Settings.TimeFormat),
                        new Color(135, 200, 255),
                        UiText.T($"Counter: {Loops.LoopTag}", $"当前计数: {Loops.LoopTag}"));
                } else {
                    bool hideTime = Settings.TimeFormat == TimeDisplayFormat.Hidden;
                    DrawKpiCard(contentX + (kpiW + gap) * 0, curY, kpiW, kpiH,
                        UiText.T($"CLEAR CHANCE ({win})", $"区间通关率 ({win})"),
                        CCTDataService.FormatRate(summary.ClearChance),
                        DebugMapOverlay.GetRateColor(summary.ClearChance),
                        UiText.T($"{summary.RoomsWithData}/{summary.TotalRooms} rooms tracked", $"已记录 {summary.RoomsWithData}/{summary.TotalRooms} 房"));

                    DrawKpiCard(contentX + (kpiW + gap) * 1, curY, kpiW, kpiH,
                        UiText.T($"AVG ROOM RATE ({win})", $"平均通过率 ({win})"),
                        CCTDataService.FormatRate(summary.AverageRate),
                        DebugMapOverlay.GetRateColor(summary.AverageRate),
                        scopeLabel);

                    DrawKpiCard(contentX + (kpiW + gap) * 2, curY, kpiW, kpiH,
                        UiText.T("WEAKEST (CHOKE)", "最薄弱房间"),
                        summary.WeakestRoom != null ? summary.WeakestRoom.RoomName : "--",
                        DebugMapOverlay.GetRateColor(summary.WeakestRate),
                        summary.WeakestRoom != null ? CCTDataService.FormatRate(summary.WeakestRate) : UiText.T("No data", "暂无数据"));

                    DrawKpiCard(contentX + (kpiW + gap) * 3, curY, kpiW, kpiH,
                        UiText.T("GOLDEN DEATHS", "金草莓死亡"),
                        $"{summary.TotalGoldenDeaths}",
                        new Color(255, 195, 75),
                        UiText.T($"Goldens: {CCT.GoldenCollectedCount}", $"已获金莓: {CCT.GoldenCollectedCount}"));

                    DrawKpiCard(contentX + (kpiW + gap) * 4, curY, kpiW, kpiH,
                        UiText.T("TIME IN VIEW", "区间累计耗时"),
                        hideTime ? UiText.T("HIDDEN", "已隐藏") : CCTDataService.FormatTicks(summary.TotalTimeTicks, Settings.TimeFormat),
                        new Color(135, 200, 255),
                        hideTime ? UiText.T("Set in Mod Options", "可在设置中开启") : UiText.T($"Save: {CCTDataService.FormatTicks(CCT.TotalTimeInSaveTicks, Settings.TimeFormat)}", $"存档: {CCTDataService.FormatTicks(CCT.TotalTimeInSaveTicks, Settings.TimeFormat)}"));
                }

                curY += kpiH + 20f;
                remainingH -= kpiH + 20f;
            }

            int maxOffset = Math.Max(0, rooms.Count - MaxVisibleBars);
            scrollOffset = Math.Clamp(scrollOffset, 0, maxOffset);
            int visCount = Math.Min(MaxVisibleBars, rooms.Count - scrollOffset);
            var visibleRooms = visCount > 0 ? rooms.GetRange(scrollOffset, visCount) : new List<RoomViewData>();

            // ---------- Main Bar Chart ----------
            if (showBars) {
                bool hasBottomRow = showMatrix || showDetail;
                float barH = hasBottomRow ? Math.Min(350f, remainingH * 0.50f) : remainingH;
                DrawBarChart(contentX, curY, contentW, barH, rooms, visibleRooms, level, active, win, scopeLabel);
                curY += barH + 18f;
                remainingH -= barH + 18f;
            }

            // ---------- Bottom Row / Focused Modes ----------
            if (showMatrix && showDetail) {
                float leftW = contentW * 0.54f - 10f;
                float rightX = contentX + leftW + 20f;
                float rightW = contentW - leftW - 20f;
                DrawAttemptMatrix(contentX, curY, leftW, remainingH, visibleRooms, level.Session.Level, maxRows: 12);
                DrawDetailAndTrendPanel(rightX, curY, rightW, remainingH, level, isLoopMode);
            } else if (showMatrix) {
                DrawAttemptMatrix(contentX, curY, contentW, remainingH, rooms, level.Session.Level, maxRows: 24);
            } else if (showDetail) {
                DrawDetailAndTrendPanel(contentX, curY, contentW, remainingH, level, isLoopMode);
            }

            // ---------- Footer ----------
            string viewKey = DebugMapOverlay.KeyLabel(Settings.CycleDashboardViewKey, "F11");
            string winKey = DebugMapOverlay.KeyLabel(Settings.CycleWindowKey, "F10");
            string closeKey = DebugMapOverlay.KeyLabel(Settings.ToggleDashboardKey, "F8");
            string footer = UiText.T(
                $"[{closeKey}/Esc] Close   [{viewKey}] View: {ViewModeLabel(mode)}   [{winKey}] Win: {win}   [A] Scope   [R] Refresh   [Left/Right/Wheel] Scroll",
                $"[{closeKey}/Esc] 关闭   [{viewKey}] 视图: {ViewModeLabel(mode)}   [{winKey}] 窗口: {win}   [A] 切换范围/数据源   [R] 刷新   [方向键/滚轮] 滚动");
            UiText.Draw(footer, new Vector2(px + pw * 0.5f, py + ph - 24f), new Vector2(0.5f, 0.5f), Vector2.One * 0.29f, Color.LightGray * 0.92f);
        }

        private void DrawBarChart(float chartX, float chartY, float chartW, float chartH, List<RoomViewData> allRooms, List<RoomViewData> visibleRooms, Level level, LoopProfile active, string win, string scopeLabel) {
            Draw.Rect(chartX, chartY, chartW, chartH, new Color(20, 25, 38) * 0.95f);
            DrawBorder(chartX, chartY, chartW, chartH, new Color(75, 95, 125) * 0.7f, 1.5f);

            UiText.Draw(UiText.T($"ROOM CONSISTENCY BAR CHART  [{scopeLabel} / {win}]", $"房间通过率柱状图  [{scopeLabel} / {win}]"),
                new Vector2(chartX + 16f, chartY + 10f), Vector2.Zero, Vector2.One * 0.33f, new Color(210, 225, 245));
            if (allRooms.Count > MaxVisibleBars) {
                UiText.Draw(UiText.T($"Showing {scrollOffset + 1}-{scrollOffset + visibleRooms.Count} / {allRooms.Count}  [Left/Right or Scroll]",
                                     $"显示 {scrollOffset + 1}-{scrollOffset + visibleRooms.Count} / {allRooms.Count}  [方向键/滚轮翻页]"),
                    new Vector2(chartX + chartW - 16f, chartY + 10f), new Vector2(1f, 0f), Vector2.One * 0.29f, Color.LightGray);
            }

            float plotX = chartX + 58f;
            float plotY = chartY + 46f;
            float plotW = chartW - 82f;
            float plotH = chartH - 102f;

            for (int g = 0; g <= 4; g++) {
                float frac = g * 0.25f;
                float gy = plotY + plotH * (1f - frac);
                Draw.Line(plotX, gy, plotX + plotW, gy, Color.White * (g == 0 ? 0.28f : 0.10f), 1.5f);
                ActiveFont.Draw($"{g * 25}%", new Vector2(plotX - 8f, gy), new Vector2(1f, 0.5f), Vector2.One * 0.26f, Color.LightGray * 0.8f);
            }

            Vector2 mouseHud = GetMouseHudPosition();
            if (visibleRooms.Count == 0) {
                UiText.Draw(UiText.T("No room data yet. Start practicing!", "暂无房间数据，开始尝试后将自动统计"),
                    new Vector2(plotX + plotW * 0.5f, plotY + plotH * 0.5f), new Vector2(0.5f, 0.5f), Vector2.One * 0.36f, Color.Gray);
                return;
            }

            float slotW = plotW / visibleRooms.Count;
            float barW = Math.Clamp(slotW * 0.66f, 12f, 64f);

            for (int i = 0; i < visibleRooms.Count; i++) {
                var r = visibleRooms[i];
                float bx = plotX + i * slotW + (slotW - barW) * 0.5f;
                float rate = r.GetRate(Settings.RateWindow);
                bool isCur = string.Equals(r.RoomName, level.Session.Level, StringComparison.OrdinalIgnoreCase);
                bool isStart = active != null && string.Equals(r.RoomName, active.StartRoom, StringComparison.OrdinalIgnoreCase);
                bool isEnd = active != null && string.Equals(r.RoomName, active.EndRoom, StringComparison.OrdinalIgnoreCase);
                bool isHovered = mouseHud.X >= plotX + i * slotW && mouseHud.X < plotX + (i + 1) * slotW && mouseHud.Y >= plotY && mouseHud.Y <= plotY + plotH + 40f;

                if (isHovered && MInput.Mouse.PressedLeftButton) selectedRoomName = r.RoomName;
                bool isSelected = string.Equals(r.RoomName, selectedRoomName, StringComparison.OrdinalIgnoreCase);

                if (isSelected || isHovered) {
                    Draw.Rect(plotX + i * slotW + 1f, plotY, slotW - 2f, plotH, Color.White * (isSelected ? 0.10f : 0.05f));
                }

                if (rate >= 0f) {
                    float bh = Math.Max(4f, plotH * Math.Clamp(rate, 0f, 1f));
                    float by = plotY + plotH - bh;
                    Color bc = DebugMapOverlay.GetRateColor(rate);
                    Draw.Rect(bx, by, barW, bh, bc * (isSelected ? 1f : 0.88f));

                    if (isCur) DrawBorder(bx - 2f, by - 2f, barW + 4f, bh + 4f, Color.Cyan, 2.5f);
                    else if (isStart) DrawBorder(bx - 2f, by - 2f, barW + 4f, bh + 4f, new Color(75, 240, 140), 2.5f);
                    else if (isEnd) DrawBorder(bx - 2f, by - 2f, barW + 4f, bh + 4f, new Color(255, 95, 95), 2.5f);

                    if (slotW >= 38f) {
                        ActiveFont.Draw($"{rate * 100f:0}%", new Vector2(bx + barW * 0.5f, by - 6f), new Vector2(0.5f, 1f), Vector2.One * 0.26f, Color.White);
                    }
                } else {
                    Draw.Rect(bx, plotY + plotH - 6f, barW, 6f, new Color(70, 80, 96));
                }

                string shortName = Truncate(r.RoomName, slotW >= 72f ? 10 : (slotW >= 48f ? 7 : 4));
                Color lblCol = isStart ? new Color(85, 240, 145) : (isEnd ? new Color(255, 115, 115) : (isCur ? Color.Cyan : Color.LightGray));
                ActiveFont.Draw(shortName, new Vector2(bx + barW * 0.5f, plotY + plotH + 10f), new Vector2(0.5f, 0f), Vector2.One * 0.25f, lblCol);

                if (isStart || isEnd) {
                    string tag = isStart && isEnd ? "S/E" : (isStart ? "S" : "E");
                    ActiveFont.Draw(tag, new Vector2(bx + barW * 0.5f, plotY + plotH + 31f), new Vector2(0.5f, 0f), Vector2.One * 0.23f, lblCol);
                }
            }
        }

        private void DrawAttemptMatrix(float x, float y, float w, float h, List<RoomViewData> sourceRooms, string currentRoom, int maxRows) {
            Draw.Rect(x, y, w, h, new Color(20, 25, 38) * 0.95f);
            DrawBorder(x, y, w, h, new Color(75, 95, 125) * 0.7f, 1.5f);
            UiText.Draw(UiText.T("RECENT 20 ATTEMPTS MATRIX (Green=Clear, Red=Death)", "最近 20 次尝试矩阵（绿=通过，红=死亡）"),
                new Vector2(x + 16f, y + 10f), Vector2.Zero, Vector2.One * 0.31f, new Color(210, 225, 245));

            if (sourceRooms.Count == 0) return;

            float padTop = 44f;
            float padBot = 14f;
            int rows = Math.Min(sourceRooms.Count, maxRows);
            float rowH = Math.Min(32f, (h - padTop - padBot) / Math.Max(1, rows));
            float nameColW = 155f;
            float deathColW = 68f;
            float cellAreaW = w - nameColW - deathColW - 36f;
            float cellGap = 4f;
            float cellW = Math.Min(48f, Math.Max(6f, (cellAreaW - 19f * cellGap) / 20f));

            // Right-aligned Deaths column header
            UiText.Draw(UiText.T("Deaths", "死亡"), new Vector2(x + w - 18f, y + 12f), new Vector2(1f, 0f), Vector2.One * 0.27f, new Color(255, 165, 130));

            int startRow = 0;
            if (sourceRooms.Count > rows) {
                int focusIdx = sourceRooms.FindIndex(r => string.Equals(r.RoomName, selectedRoomName ?? currentRoom, StringComparison.OrdinalIgnoreCase));
                if (focusIdx >= 0) startRow = Math.Clamp(focusIdx - rows / 2, 0, sourceRooms.Count - rows);
            }

            for (int r = 0; r < rows; r++) {
                var room = sourceRooms[startRow + r];
                float ry = y + padTop + r * rowH;
                bool isSel = string.Equals(room.RoomName, selectedRoomName, StringComparison.OrdinalIgnoreCase);

                if (isSel) Draw.Rect(x + 8f, ry - 1f, w - 16f, rowH - 1f, Color.Cyan * 0.12f);

                ActiveFont.Draw(Truncate(room.RoomName, 14), new Vector2(x + 16f, ry + rowH * 0.44f), new Vector2(0f, 0.5f), Vector2.One * 0.27f, isSel ? Color.Cyan : Color.LightGray);

                var att = room.Attempts;
                int count = att != null ? Math.Min(20, att.Count) : 0;
                int startIdx = att != null ? Math.Max(0, att.Count - count) : 0;
                float cx0 = x + nameColW;

                for (int c = 0; c < 20; c++) {
                    float cx = cx0 + c * (cellW + cellGap);
                    float cy = ry + 3f;
                    float ch = Math.Max(6f, rowH - 8f);
                    int mapped = c - (20 - count);
                    if (mapped >= 0) {
                        bool ok = att[startIdx + mapped];
                        Draw.Rect(cx, cy, cellW, ch, ok ? new Color(60, 220, 125) : new Color(240, 75, 85));
                    } else {
                        Draw.Rect(cx, cy, cellW, ch, new Color(42, 48, 62));
                    }
                }

                Color deathCol = room.GoldenDeaths == 0 ? new Color(110, 225, 150) : new Color(255, 145, 120);
                ActiveFont.Draw($"{room.GoldenDeaths}", new Vector2(x + w - 20f, ry + rowH * 0.44f), new Vector2(1f, 0.5f), Vector2.One * 0.27f, deathCol);
            }
        }

        private void DrawDetailAndTrendPanel(float x, float y, float w, float h, Level level, bool isLoopMode) {
            Draw.Rect(x, y, w, h, new Color(20, 25, 38) * 0.95f);
            DrawBorder(x, y, w, h, new Color(75, 95, 125) * 0.7f, 1.5f);

            string focusName = !string.IsNullOrEmpty(selectedRoomName) ? selectedRoomName : level.Session.Level;
            RoomViewData room = null;
            bool found = isLoopMode
                ? Loops.Session.TryGetRoomView(focusName, out room)
                : CCT.TryGetRoom(focusName, out room);

            if (!found || room == null) {
                UiText.Draw(UiText.T($"ROOM DETAIL: {focusName}", $"房间详情: {focusName}"), new Vector2(x + 16f, y + 10f), Vector2.Zero, Vector2.One * 0.32f, Color.White);
                UiText.Draw(UiText.T("No stats recorded for this room yet.", "该房间暂未产生统计数据"), new Vector2(x + w * 0.5f, y + h * 0.5f), new Vector2(0.5f, 0.5f), Vector2.One * 0.32f, Color.Gray);
                return;
            }

            float curWinRate = room.GetRate(Settings.RateWindow);

            UiText.Draw(UiText.T($"ROOM DETAIL: {room.RoomName}", $"房间详情: {room.RoomName}"), new Vector2(x + 16f, y + 10f), Vector2.Zero, Vector2.One * 0.33f, Color.Cyan);
            string meta = $"L5:{CCTDataService.FormatRate(room.GetRate(RateWindow.Last5))}  L10:{CCTDataService.FormatRate(room.GetRate(RateWindow.Last10))}  L20:{CCTDataService.FormatRate(room.GetRate(RateWindow.Last20))}  ALL:{CCTDataService.FormatRate(room.GetRate(RateWindow.All))}";
            ActiveFont.Draw(meta, new Vector2(x + 16f, y + 36f), Vector2.Zero, Vector2.One * 0.27f, Color.LightGray);

            string timePart = Settings.TimeFormat == TimeDisplayFormat.Hidden
                ? ""
                : UiText.T($"  |  Time: {CCTDataService.FormatTicks(room.TimeSpentTicks, Settings.TimeFormat)}",
                           $"  |  耗时: {CCTDataService.FormatTicks(room.TimeSpentTicks, Settings.TimeFormat)}");
            string meta2 = UiText.T(
                $"Streak: {room.SuccessStreak} (Best {room.SuccessStreakBest})  |  PassRate: {CCTDataService.FormatRate(curWinRate)}  |  Deaths: {room.GoldenDeaths}{timePart}",
                $"连续通过: {room.SuccessStreak} (最佳 {room.SuccessStreakBest})  |  通过率: {CCTDataService.FormatRate(curWinRate)}  |  死亡: {room.GoldenDeaths}{timePart}");
            UiText.Draw(meta2, new Vector2(x + 16f, y + 58f), Vector2.Zero, Vector2.One * 0.26f, new Color(255, 220, 130));

            // Chart A: Rolling 5-attempt pass rate — label placed cleanly ABOVE plot box (fixes overlap!)
            bool showSess = Settings.ShowSessionHistory;
            float tx = x + 52f;
            float tw = w - 72f;
            float headerGap = 22f;
            float labelY1 = y + 86f;
            float ty = labelY1 + headerGap;
            float th = showSess ? Math.Max(60f, (h - 166f) * 0.56f) : Math.Max(80f, h - 126f);

            UiText.Draw(UiText.T("Rolling-5 Pass Rate", "近 5 次滚动通过率"), new Vector2(tx, labelY1), Vector2.Zero, Vector2.One * 0.25f, Color.LightGray * 0.92f);
            Draw.Rect(tx, ty, tw, th, new Color(12, 16, 26) * 0.88f);
            DrawBorder(tx, ty, tw, th, Color.White * 0.08f, 1f);

            // Axis ticks (100% / 50% / 0%)
            float innerTop = ty + 8f;
            float innerBot = ty + th - 8f;
            float innerH = Math.Max(10f, innerBot - innerTop);
            Draw.Line(tx, innerTop, tx + tw, innerTop, Color.White * 0.06f, 1f);
            Draw.Line(tx, innerTop + innerH * 0.5f, tx + tw, innerTop + innerH * 0.5f, Color.White * 0.12f, 1f);
            Draw.Line(tx, innerBot, tx + tw, innerBot, Color.White * 0.08f, 1f);
            ActiveFont.Draw("100%", new Vector2(tx - 6f, innerTop), new Vector2(1f, 0.5f), Vector2.One * 0.20f, Color.Gray);
            ActiveFont.Draw("50%", new Vector2(tx - 6f, innerTop + innerH * 0.5f), new Vector2(1f, 0.5f), Vector2.One * 0.20f, Color.Gray);
            ActiveFont.Draw("0%", new Vector2(tx - 6f, innerBot), new Vector2(1f, 0.5f), Vector2.One * 0.20f, Color.Gray);

            var att = room.Attempts;
            if (att != null && att.Count >= 2) {
                var pts = new List<float>(att.Count);
                for (int i = 0; i < att.Count; i++) {
                    int s = Math.Max(0, i - 4);
                    int ok = 0;
                    for (int j = s; j <= i; j++) if (att[j]) ok++;
                    pts.Add((float)ok / (i - s + 1));
                }

                for (int i = 1; i < pts.Count; i++) {
                    float x1 = tx + (i - 1) * tw / Math.Max(1, pts.Count - 1);
                    float y1 = innerBot - pts[i - 1] * innerH;
                    float x2 = tx + i * tw / Math.Max(1, pts.Count - 1);
                    float y2 = innerBot - pts[i] * innerH;
                    Draw.Line(x1, y1, x2, y2, DebugMapOverlay.GetRateColor(pts[i]), 3f);
                }
            } else {
                UiText.Draw(UiText.T("Need >= 2 attempts", "至少需要 2 次尝试"), new Vector2(tx + tw * 0.5f, ty + th * 0.5f), new Vector2(0.5f, 0.5f), Vector2.One * 0.24f, Color.Gray);
            }

            // Chart B: Loop history (in loop mode) or CCT session history (in CCT mode) — label ABOVE box!
            if (showSess) {
                float labelY2 = ty + th + 14f;
                float sy = labelY2 + headerGap;
                float sh = Math.Max(46f, (y + h - 18f) - sy);
                float sTop = sy + 6f;
                float sBot = sy + sh - 6f;
                float sH = Math.Max(8f, sBot - sTop);

                if (isLoopMode) {
                    var triesHist = Loops.Session.AttemptsPerCompletedLoop;
                    int curLoopNum = Loops.Session.CurrentLoopNumber;
                    int curLoopDeaths = Math.Max(0, Loops.Session.CurrentAttemptNumber - 1);

                    // Build recent bars (up to last 15 completed loops + current ongoing loop)
                    var bars = new List<(int LoopNum, int Deaths, bool Current)>();
                    int startIdx = Math.Max(0, triesHist.Count - 15);
                    for (int i = startIdx; i < triesHist.Count; i++) {
                        bars.Add((i + 1, Math.Max(0, triesHist[i] - 1), false));
                    }
                    bars.Add((curLoopNum, curLoopDeaths, true));

                    UiText.Draw(UiText.T(
                        $"Deaths per Loop ({triesHist.Count} done  |  Current #{curLoopNum}: {curLoopDeaths}d)",
                        $"每次循环死亡次数（已完成 {triesHist.Count} 次  |  当前 #{curLoopNum}: {curLoopDeaths} 死）"),
                        new Vector2(tx, labelY2), Vector2.Zero, Vector2.One * 0.24f, Color.LightGray * 0.92f);
                    Draw.Rect(tx, sy, tw, sh, new Color(12, 16, 26) * 0.88f);
                    DrawBorder(tx, sy, tw, sh, Color.White * 0.08f, 1f);

                    int maxDeaths = 1;
                    foreach (var b in bars) if (b.Deaths > maxDeaths) maxDeaths = b.Deaths;

                    float barTopPad = 18f;
                    float barBotPad = 18f;
                    float usableH = Math.Max(10f, sh - barTopPad - barBotPad);
                    float slotW = tw / Math.Max(1, bars.Count);
                    float barW = Math.Clamp(slotW * 0.62f, 8f, 36f);

                    for (int i = 0; i < bars.Count; i++) {
                        var b = bars[i];
                        float bx = tx + i * slotW + (slotW - barW) * 0.5f;
                        float baseY = sy + sh - barBotPad;
                        float bh = b.Deaths == 0 ? 5f : Math.Max(8f, usableH * b.Deaths / maxDeaths);
                        float by = baseY - bh;

                        Color bc = b.Deaths == 0
                            ? new Color(65, 225, 130)
                            : (b.Deaths <= 2 ? new Color(250, 200, 75) : (b.Deaths <= 5 ? new Color(250, 130, 60) : new Color(240, 75, 85)));

                        if (b.Current) {
                            Draw.Rect(bx, by, barW, bh, bc * 0.45f);
                            DrawBorder(bx, by, barW, bh, Color.Cyan, 1.5f);
                        } else {
                            Draw.Rect(bx, by, barW, bh, bc * 0.92f);
                        }

                        ActiveFont.Draw($"{b.Deaths}", new Vector2(bx + barW * 0.5f, by - 2f), new Vector2(0.5f, 1f), Vector2.One * 0.21f, b.Current ? Color.Cyan : Color.White);
                        ActiveFont.Draw($"#{b.LoopNum}", new Vector2(bx + barW * 0.5f, baseY + 2f), new Vector2(0.5f, 0f), Vector2.One * 0.20f, b.Current ? Color.Cyan : Color.LightGray);
                    }
                } else {
                    var hist = CCT.SessionHistory;
                    UiText.Draw(UiText.T($"Session History ({hist.Count} sessions)", $"历史会话通过率（共 {hist.Count} 次）"),
                        new Vector2(tx, labelY2), Vector2.Zero, Vector2.One * 0.25f, Color.LightGray * 0.92f);
                    Draw.Rect(tx, sy, tw, sh, new Color(12, 16, 26) * 0.88f);
                    DrawBorder(tx, sy, tw, sh, Color.White * 0.08f, 1f);

                    if (hist != null && hist.Count >= 2) {
                        for (int i = 1; i < hist.Count; i++) {
                            float v1 = Math.Clamp(hist[i - 1].TotalSuccessRate, 0f, 1f);
                            float v2 = Math.Clamp(hist[i].TotalSuccessRate, 0f, 1f);
                            float x1 = tx + (i - 1) * tw / Math.Max(1, hist.Count - 1);
                            float y1 = sBot - v1 * sH;
                            float x2 = tx + i * tw / Math.Max(1, hist.Count - 1);
                            float y2 = sBot - v2 * sH;
                            Draw.Line(x1, y1, x2, y2, new Color(115, 200, 255), 2.5f);
                        }
                    } else {
                        UiText.Draw(UiText.T("Need >= 2 sessions", "至少需要 2 次会话"), new Vector2(tx + tw * 0.5f, sy + sh * 0.5f), new Vector2(0.5f, 0.5f), Vector2.One * 0.24f, Color.Gray);
                    }
                }
            }
        }

        private static void DrawKpiCard(float x, float y, float w, float h, string label, string value, Color valueColor, string sub) {
            Draw.Rect(x, y, w, h, new Color(22, 28, 44) * 0.96f);
            DrawBorder(x, y, w, h, valueColor * 0.45f, 2f);
            Draw.Rect(x, y, 5f, h, valueColor);
            UiText.Draw(label, new Vector2(x + 16f, y + 10f), Vector2.Zero, Vector2.One * 0.25f, Color.LightGray);
            UiText.Draw(Truncate(value, 14), new Vector2(x + 16f, y + 32f), Vector2.Zero, Vector2.One * 0.46f, valueColor);
            UiText.Draw(sub, new Vector2(x + 16f, y + h - 22f), Vector2.Zero, Vector2.One * 0.23f, Color.Gray);
        }

        private static float DrawBadge(float rightX, float y, string text, Color bg) {
            Vector2 sz = UiText.Measure(text) * 0.26f;
            float w = sz.X + 20f;
            float h = sz.Y + 10f;
            float x = rightX - w;
            Draw.Rect(x, y, w, h, bg * 0.9f);
            UiText.Draw(text, new Vector2(x + w * 0.5f, y + h * 0.5f), new Vector2(0.5f, 0.5f), Vector2.One * 0.26f, Color.White);
            return x;
        }

        private static void DrawBorder(float x, float y, float w, float h, Color color, float t) {
            Draw.Rect(x, y, w, t, color);
            Draw.Rect(x, y + h - t, w, t, color);
            Draw.Rect(x, y, t, h, color);
            Draw.Rect(x + w - t, y, t, h, color);
        }

        private static string Truncate(string s, int maxLen) {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= maxLen ? s : s.Substring(0, maxLen - 1) + "~";
        }

        private static Vector2 GetMouseHudPosition() {
            Matrix inv = Matrix.Invert(Engine.ScreenMatrix);
            return Vector2.Transform(MInput.Mouse.Position, inv);
        }
    }
}
