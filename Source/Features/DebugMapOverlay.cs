using System;
using System.Collections.Generic;
using System.Reflection;
using Celeste.Editor;
using Celeste.Mod.RoomLoopCCT.Data;
using Celeste.Mod.RoomLoopCCT.UI;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Monocle;

namespace Celeste.Mod.RoomLoopCCT.Features {
    /// <summary>
    /// Integrates with Celeste's Debug Map (F6 / Tab MapEditor):
    /// - Single-key Start/End selection (default G, rebindable)
    /// - Cycle loop profiles (Custom / Checkpoint / CCT Segment / Saved) via [ / ] (rebindable)
    /// - Toggle CCT heatmap overlay via C (rebindable)
    /// - Toggle Loop ON/OFF via L, Clear Custom via X
    /// Uses Engine.ScreenMatrix (virtual 1920x1080) to match MapEditor.orig_Render exactly.
    /// </summary>
    public class DebugMapOverlay {
        private const float VirtualW = 1920f;
        private const float VirtualH = 1080f;

        private static readonly FieldInfo AreaField =
            typeof(MapEditor).GetField("area", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? typeof(MapEditor).GetField("area", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo CameraField =
            typeof(MapEditor).GetField("Camera", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo LevelsField =
            typeof(MapEditor).GetField("levels", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo MousePosField =
            typeof(MapEditor).GetField("mousePosition", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private LoopManager Loops => RoomLoopCCTModule.Loops;
        private CCTDataService CCT => RoomLoopCCTModule.CCTData;
        private RoomLoopCCTSettings Settings => RoomLoopCCTModule.Settings;

        public void Hook() {
            On.Celeste.Editor.MapEditor.ctor += OnMapEditorCtor;
            On.Celeste.Editor.MapEditor.Update += OnMapEditorUpdate;
            On.Celeste.Editor.MapEditor.Render += OnMapEditorRender;

            if (AreaField == null || CameraField == null || LevelsField == null || MousePosField == null) {
                Logger.Log(LogLevel.Error, "RoomLoopCCT",
                    $"MapEditor reflection missing fields: area={AreaField != null}, Camera={CameraField != null}, levels={LevelsField != null}, mousePosition={MousePosField != null}");
            }
        }

        public void Unhook() {
            On.Celeste.Editor.MapEditor.ctor -= OnMapEditorCtor;
            On.Celeste.Editor.MapEditor.Update -= OnMapEditorUpdate;
            On.Celeste.Editor.MapEditor.Render -= OnMapEditorRender;
        }

        private static AreaKey? GetArea(MapEditor self) {
            if (AreaField == null) return null;
            object val = AreaField.IsStatic ? AreaField.GetValue(null) : AreaField.GetValue(self);
            return val is AreaKey ak ? ak : null;
        }

        private static bool IsKeyJustPressed(Keys key) {
            if (key == Keys.None) return false;
            var kb = MInput.Keyboard;
            return kb.CurrentState.IsKeyDown(key) && !kb.PreviousState.IsKeyDown(key);
        }

        private static bool BindingPressed(ButtonBinding binding, Keys fallback) {
            if (binding != null) {
                bool hasKeys = binding.Keys != null && binding.Keys.Count > 0;
                bool hasButtons = binding.Buttons != null && binding.Buttons.Count > 0;

                // Read raw KeyboardState edges directly inside MapEditor so neither
                // VirtualButton.consumed nor MInput.Disabled can swallow hotkeys.
                if (hasKeys) {
                    foreach (var k in binding.Keys) {
                        if (IsKeyJustPressed(k)) return true;
                    }
                }
                if (hasButtons && MInput.GamePads != null && MInput.GamePads.Length > 0) {
                    foreach (var b in binding.Buttons) {
                        if ((int)b != 0 && MInput.GamePads[0].Pressed(b)) return true;
                    }
                }
                if (hasKeys || hasButtons) return false;
            }
            return IsKeyJustPressed(fallback);
        }

        private static Vector2 GetMouseWorld(MapEditor self, Camera camera) {
            return MousePosField != null ? (Vector2)MousePosField.GetValue(self) : Vector2.Zero;
        }

        public static string KeyLabel(ButtonBinding binding, string fallback) {
            if (binding?.Keys != null && binding.Keys.Count > 0) {
                return binding.Keys[0] switch {
                    Keys.OemOpenBrackets => "[",
                    Keys.OemCloseBrackets => "]",
                    var k => k.ToString()
                };
            }
            return fallback;
        }

        private void OnMapEditorCtor(On.Celeste.Editor.MapEditor.orig_ctor orig, MapEditor self, AreaKey area, bool reloadMapData) {
            orig(self, area, reloadMapData);
            try {
                MapData mapData = AreaData.Get(area)?.Mode[(int)area.Mode]?.MapData;
                CCT.ForceRefresh(area, mapData);
                Logger.Log(LogLevel.Info, "RoomLoopCCT", $"DebugMap opened for '{CCTDataService.GetChapterUID(area)}' (pickKey={KeyLabel(Settings.DebugPickRoomKey, "G")})");
            } catch (Exception ex) {
                Logger.Log(LogLevel.Warn, "RoomLoopCCT", $"MapEditor ctor CCT refresh error: {ex.Message}");
            }
        }

        private void OnMapEditorUpdate(On.Celeste.Editor.MapEditor.orig_Update orig, MapEditor self) {
            orig(self);

            AreaKey? areaOpt = GetArea(self);
            if (!areaOpt.HasValue || LevelsField == null || MousePosField == null) return;
            AreaKey area = areaOpt.Value;

            var levels = LevelsField.GetValue(self) as List<LevelTemplate>;
            Camera camera = CameraField?.GetValue(null) as Camera;
            Vector2 mouseWorld = GetMouseWorld(self, camera);
            LevelTemplate hovered = FindHoveredRoom(levels, mouseWorld);

            var kb = MInput.Keyboard;
            bool noMod = !kb.Check(Keys.LeftControl) && !kb.Check(Keys.RightControl)
                         && !kb.Check(Keys.LeftAlt) && !kb.Check(Keys.RightAlt);

            if (noMod && BindingPressed(Settings.DebugPickRoomKey, Keys.G)) {
                if (hovered != null) {
                    Loops.PickRoomSingleButton(area, hovered.Name);
                } else {
                    Logger.Log(LogLevel.Info, "RoomLoopCCT", $"Pick key pressed in '{CCTDataService.GetChapterUID(area)}' but no room hovered at ({mouseWorld.X:0.#}, {mouseWorld.Y:0.#})");
                    Loops.ShowToast(UiText.T("Hover a room first to pick START/END", "请先将鼠标悬停在房间上再按选择键"), Color.Orange, 1.8f);
                }
            } else if (noMod && BindingPressed(Settings.ToggleDebugHeatmapKey, Keys.C)) {
                Settings.ShowDebugMapCCT = !Settings.ShowDebugMapCCT;
                RoomLoopCCTModule.Instance.SaveSettings();
                Loops.ShowToast($"Debug CCT Heatmap: {(Settings.ShowDebugMapCCT ? "ON" : "OFF")}", Color.Cyan);
            } else if (noMod && BindingPressed(Settings.PrevProfileKey, Keys.OemOpenBrackets)) {
                Loops.CycleProfile(area, -1);
            } else if (noMod && BindingPressed(Settings.NextProfileKey, Keys.OemCloseBrackets)) {
                Loops.CycleProfile(area, +1);
            } else if (noMod && IsKeyJustPressed(Keys.L)) {
                Settings.LoopEnabled = !Settings.LoopEnabled;
                RoomLoopCCTModule.Instance.SaveSettings();
                Loops.ShowToast($"Loop: {(Settings.LoopEnabled ? "ON" : "OFF")}", Settings.LoopEnabled ? Color.LightGreen : Color.Orange);
            } else if (noMod && IsKeyJustPressed(Keys.X)) {
                Loops.ClearRooms(area);
            }

            if (Loops.ToastTimer > 0f) {
                Loops.Update(0f, null);
            }
        }

        private void OnMapEditorRender(On.Celeste.Editor.MapEditor.orig_Render orig, MapEditor self) {
            orig(self);

            AreaKey? areaOpt = GetArea(self);
            if (!areaOpt.HasValue || CameraField == null || LevelsField == null || MousePosField == null) return;
            AreaKey area = areaOpt.Value;

            Camera camera = CameraField.GetValue(null) as Camera;
            var levels = LevelsField.GetValue(self) as List<LevelTemplate>;
            if (camera == null || levels == null) return;
            Vector2 mouseWorld = GetMouseWorld(self, camera);

            var active = Loops.GetActiveProfile(area, out int activeIdx, out var allProfiles);
            string startName = active?.StartRoom;
            string endName = active?.EndRoom;

            var rangeRooms = CCT.GetRoomsForScope(DashboardScope.Auto, startName, endName, out string scopeLabel, out bool isRange, out _, out _);
            var inRangeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (isRange) {
                foreach (var r in rangeRooms) inRangeSet.Add(r.RoomName);
            }

            LevelTemplate startTpl = null;
            LevelTemplate endTpl = null;
            LevelTemplate hovered = FindHoveredRoom(levels, mouseWorld);

            var matrix = camera.Matrix;
            float vw = VirtualW;
            float vh = VirtualH;

            Draw.SpriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, Engine.ScreenMatrix);

            try {
                foreach (var tpl in levels) {
                    if (tpl.Dummy) continue;

                    if (string.Equals(tpl.Name, startName, StringComparison.OrdinalIgnoreCase)) startTpl = tpl;
                    if (string.Equals(tpl.Name, endName, StringComparison.OrdinalIgnoreCase)) endTpl = tpl;

                    Vector2 topLeft = Vector2.Transform(new Vector2(tpl.X, tpl.Y), matrix);
                    Vector2 botRight = Vector2.Transform(new Vector2(tpl.X + tpl.Width, tpl.Y + tpl.Height), matrix);
                    float w = botRight.X - topLeft.X;
                    float h = botRight.Y - topLeft.Y;

                    if (botRight.X < 0 || botRight.Y < 0 || topLeft.X > vw || topLeft.Y > vh) continue;

                    bool hasCct = CCT.TryGetRoom(tpl.Name, out RoomViewData roomData) && roomData.HasStats;
                    float rate = hasCct ? roomData.GetRate(Settings.RateWindow) : -1f;

                    if (Settings.ShowDebugMapCCT && hasCct && rate >= 0f) {
                        Color c = GetRateColor(rate);
                        Draw.Rect(topLeft.X, topLeft.Y, w, h, c * 0.28f);
                        DrawBorder(topLeft.X, topLeft.Y, w, h, c * 0.85f, 1.5f);

                        if (w >= 46f && h >= 22f) {
                            string pct = $"{rate * 100f:0}%";
                            float scale = Math.Clamp(Math.Min(w / 140f, h / 60f), 0.28f, 0.55f);
                            Vector2 center = new(topLeft.X + w * 0.5f, topLeft.Y + h * 0.5f);
                            ActiveFont.DrawOutline(pct, center, new Vector2(0.5f, 0.5f), Vector2.One * scale, Color.White, 2f, Color.Black * 0.9f);
                        }
                    }

                    if (inRangeSet.Contains(tpl.Name)
                        && !string.Equals(tpl.Name, startName, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(tpl.Name, endName, StringComparison.OrdinalIgnoreCase)) {
                        DrawBorder(topLeft.X + 2f, topLeft.Y + 2f, Math.Max(0f, w - 4f), Math.Max(0f, h - 4f), new Color(80, 220, 255) * 0.78f, 2f);
                    }
                }

                // Arrow points from START -> END (forward progression direction of the loop)
                if (startTpl != null && endTpl != null && startTpl != endTpl) {
                    Vector2 pStart = Vector2.Transform(new Vector2(startTpl.X + startTpl.Width * 0.5f, startTpl.Y + startTpl.Height * 0.5f), matrix);
                    Vector2 pEnd = Vector2.Transform(new Vector2(endTpl.X + endTpl.Width * 0.5f, endTpl.Y + endTpl.Height * 0.5f), matrix);
                    Color lineColor = Settings.LoopEnabled ? new Color(255, 215, 90) : Color.Gray * 0.75f;
                    DrawDashedArrow(pStart, pEnd, lineColor, 3f);
                }

                if (startTpl != null) DrawTaggedRoom(startTpl, matrix, startTpl == endTpl ? "START/END" : "START", startTpl == endTpl ? new Color(255, 190, 80) : new Color(65, 235, 130));
                else if (endTpl != null) DrawTaggedRoom(endTpl, matrix, "END", new Color(255, 95, 95));
                if (endTpl != null && startTpl != null && startTpl != endTpl) DrawTaggedRoom(endTpl, matrix, "END", new Color(255, 95, 95));

                if (hovered != null) {
                    string extra = "";
                    if (CCT.TryGetRoom(hovered.Name, out var hd) && hd.HasStats) {
                        extra = UiText.T(
                            $"  |  {WindowLabel(Settings.RateWindow)}: {CCTDataService.FormatRate(hd.GetRate(Settings.RateWindow))}  |  G-Deaths: {hd.GoldenDeaths}  |  Streak: {hd.SuccessStreak}",
                            $"  |  {WindowLabel(Settings.RateWindow)}: {CCTDataService.FormatRate(hd.GetRate(Settings.RateWindow))}  |  金死: {hd.GoldenDeaths}  |  连续: {hd.SuccessStreak}");
                    }
                    string tip = UiText.T($"Hover: {hovered.Name}{extra}", $"当前房间: {hovered.Name}{extra}");
                    DrawPillBanner(vw * 0.5f, 22f, tip, Color.White, new Color(18, 22, 32) * 0.88f, new Color(90, 180, 255) * 0.75f, 0.42f);
                }

                DrawLegendPanel(active, activeIdx, allProfiles.Count, rangeRooms, scopeLabel, vh);

                if (Loops.ToastTimer > 0f && !string.IsNullOrEmpty(Loops.ToastMessage)) {
                    float alpha = Math.Clamp(Loops.ToastTimer / 0.4f, 0f, 1f);
                    DrawPillBanner(vw * 0.5f, 68f, Loops.ToastMessage, Loops.ToastColor * alpha, new Color(12, 16, 24) * (0.92f * alpha), Loops.ToastColor * (0.85f * alpha), 0.48f);
                }
            } finally {
                Draw.SpriteBatch.End();
            }
        }

        private void DrawLegendPanel(LoopProfile active, int activeIdx, int profileCount, List<RoomViewData> rangeRooms, string scopeLabel, float viewHeight) {
            float x = 22f;
            float panelW = 680f;
            float panelH = 152f;
            float y = viewHeight - panelH - 22f;

            Draw.Rect(x, y, panelW, panelH, new Color(12, 16, 26) * 0.90f);
            DrawBorder(x, y, panelW, panelH, new Color(100, 160, 220) * 0.70f, 2f);

            string startLabel = string.IsNullOrEmpty(active?.StartRoom) ? UiText.T("(unset)", "(未设置)") : active.StartRoom;
            string endLabel = string.IsNullOrEmpty(active?.EndRoom) ? UiText.T("(unset)", "(未设置)") : active.EndRoom;
            string stateLabel = Settings.LoopEnabled ? UiText.T("ON", "开") : UiText.T("OFF", "关");
            Color stateCol = Settings.LoopEnabled ? new Color(90, 240, 145) : new Color(255, 130, 90);

            string profileTitle = UiText.T(
                $"PROFILE [{activeIdx + 1}/{Math.Max(1, profileCount)}]: {active?.Label ?? "CUSTOM"}  {Loops.LoopTag}  (CP:{CCT.CheckpointRanges.Count})",
                $"分段 [{activeIdx + 1}/{Math.Max(1, profileCount)}]: {active?.Label ?? "CUSTOM"}  {Loops.LoopTag}  (CP:{CCT.CheckpointRanges.Count})");
            UiText.Draw(profileTitle, new Vector2(x + 14f, y + 10f), Vector2.Zero, Vector2.One * 0.36f, new Color(120, 215, 255));
            UiText.Draw(UiText.T($"Loop: {stateLabel} ({Settings.TriggerMode})", $"循环: {stateLabel}"), new Vector2(x + panelW - 14f, y + 10f), new Vector2(1f, 0f), Vector2.One * 0.33f, stateCol);

            string pickKey = KeyLabel(Settings.DebugPickRoomKey, "G");
            string heatKey = KeyLabel(Settings.ToggleDebugHeatmapKey, "C");
            string prevKey = KeyLabel(Settings.PrevProfileKey, "[");
            string nextKey = KeyLabel(Settings.NextProfileKey, "]");

            string nextStep = Loops.IsPickingEnd
                ? UiText.T($"Next [{pickKey}]: END", $"下一步 [{pickKey}]: 选终点")
                : UiText.T($"Next [{pickKey}]: START", $"下一步 [{pickKey}]: 选起点");
            UiText.Draw(UiText.T($"START: {startLabel}", $"起点: {startLabel}"), new Vector2(x + 14f, y + 38f), Vector2.Zero, Vector2.One * 0.35f, new Color(80, 235, 140));
            UiText.Draw(UiText.T($"END: {endLabel}", $"终点: {endLabel}"), new Vector2(x + 260f, y + 38f), Vector2.Zero, Vector2.One * 0.35f, new Color(255, 110, 110));
            UiText.Draw(nextStep, new Vector2(x + panelW - 14f, y + 38f), new Vector2(1f, 0f), Vector2.One * 0.31f, Loops.IsPickingEnd ? Color.Gold : Color.LightGray);

            var summary = CCTDataService.ComputeSummary(rangeRooms, Settings.RateWindow);
            string heatState = Settings.ShowDebugMapCCT ? UiText.T("ON", "开") : UiText.T("OFF", "关");
            string rangeText = UiText.T(
                $"{scopeLabel}: Clear {CCTDataService.FormatRate(summary.ClearChance)} | Avg {CCTDataService.FormatRate(summary.AverageRate)} | Choke: {summary.WeakestRoom?.RoomName ?? "--"} | Heatmap: {heatState}",
                $"{scopeLabel}: 通关率 {CCTDataService.FormatRate(summary.ClearChance)} | 均值 {CCTDataService.FormatRate(summary.AverageRate)} | 难点: {summary.WeakestRoom?.RoomName ?? "--"} | 热力图: {heatState}");
            UiText.Draw(rangeText, new Vector2(x + 14f, y + 69f), Vector2.Zero, Vector2.One * 0.30f, Color.White * 0.92f);

            string keysLine = UiText.T(
                $"[{pickKey}] Pick Start/End   [{prevKey}/{nextKey}] Switch Profile   [{heatKey}] Heatmap   [L] Loop   [X] Clear Custom",
                $"[{pickKey}] 一键选起终点   [{prevKey}/{nextKey}] 切分段   [{heatKey}] 热力图   [L] 开关循环   [X] 清除自定义");
            UiText.Draw(keysLine, new Vector2(x + 14f, y + 108f), Vector2.Zero, Vector2.One * 0.29f, Color.LightGray);
        }

        private static void DrawTaggedRoom(LevelTemplate tpl, Matrix matrix, string tag, Color color) {
            Vector2 tl = Vector2.Transform(new Vector2(tpl.X, tpl.Y), matrix);
            Vector2 br = Vector2.Transform(new Vector2(tpl.X + tpl.Width, tpl.Y + tpl.Height), matrix);
            float w = br.X - tl.X;
            float h = br.Y - tl.Y;

            DrawBorder(tl.X - 2f, tl.Y - 2f, w + 4f, h + 4f, color, 4f);
            Vector2 badgeSize = ActiveFont.Measure(tag) * 0.34f;
            float bx = tl.X;
            float by = tl.Y - badgeSize.Y - 8f;
            Draw.Rect(bx, by, badgeSize.X + 12f, badgeSize.Y + 4f, color);
            ActiveFont.Draw(tag, new Vector2(bx + 6f, by + 2f), Vector2.Zero, Vector2.One * 0.34f, Color.Black);
        }

        private static void DrawDashedArrow(Vector2 from, Vector2 to, Color color, float thickness) {
            Vector2 delta = to - from;
            float dist = delta.Length();
            if (dist < 6f) return;
            Vector2 dir = delta / dist;

            float dash = 14f;
            float gap = 10f;
            for (float d = 0f; d < dist; d += dash + gap) {
                float endD = Math.Min(d + dash, dist);
                Draw.Line(from + dir * d, from + dir * endD, color, thickness);
            }

            Vector2 headPos = to - dir * Math.Min(22f, dist * 0.35f);
            Vector2 perp = new(-dir.Y, dir.X);
            Draw.Line(headPos, headPos - dir * 16f + perp * 9f, color, thickness + 1f);
            Draw.Line(headPos, headPos - dir * 16f - perp * 9f, color, thickness + 1f);
        }

        private static LevelTemplate FindHoveredRoom(List<LevelTemplate> levels, Vector2 worldPos) {
            if (levels == null) return null;
            for (int i = levels.Count - 1; i >= 0; i--) {
                var t = levels[i];
                if (t == null || t.Dummy) continue;
                float minX = Math.Min(t.X, t.X + t.Width);
                float maxX = Math.Max(t.X, t.X + t.Width);
                float minY = Math.Min(t.Y, t.Y + t.Height);
                float maxY = Math.Max(t.Y, t.Y + t.Height);
                if (worldPos.X >= minX && worldPos.X <= maxX && worldPos.Y >= minY && worldPos.Y <= maxY) {
                    return t;
                }
            }
            return null;
        }

        public static Color GetRateColor(float rate) {
            if (rate < 0f) return new Color(110, 120, 138);
            if (rate >= 0.85f) return new Color(60, 225, 130);
            if (rate >= 0.65f) return new Color(165, 225, 85);
            if (rate >= 0.45f) return new Color(250, 200, 70);
            if (rate >= 0.25f) return new Color(250, 130, 60);
            return new Color(240, 75, 85);
        }

        public static string WindowLabel(RateWindow window) => window switch {
            RateWindow.Last5 => "L5",
            RateWindow.Last10 => "L10",
            RateWindow.Last20 => "L20",
            _ => "ALL"
        };

        private static void DrawBorder(float x, float y, float w, float h, Color color, float t) {
            Draw.Rect(x, y, w, t, color);
            Draw.Rect(x, y + h - t, w, t, color);
            Draw.Rect(x, y, t, h, color);
            Draw.Rect(x + w - t, y, t, h, color);
        }

        private static void DrawPillBanner(float centerX, float topY, string text, Color fg, Color bg, Color border, float scale) {
            Vector2 size = UiText.Measure(text) * scale;
            float w = size.X + 28f;
            float h = size.Y + 12f;
            float x = centerX - w * 0.5f;
            Draw.Rect(x, topY, w, h, bg);
            DrawBorder(x, topY, w, h, border, 2f);
            UiText.Draw(text, new Vector2(centerX, topY + h * 0.5f), new Vector2(0.5f, 0.5f), Vector2.One * scale, fg);
        }
    }
}
