using System;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.RoomLoopCCT.UI {
    /// <summary>
    /// Centralized EN/ZH localization helper for HUD, Dashboard, Debug Map, and Toasts.
    /// Automatically switches to Celeste's built-in Chinese PixelFont when forcing Chinese
    /// while the game itself is running in a non-Chinese language (prevents missing glyph squares).
    /// </summary>
    public static class UiText {
        private static PixelFont cachedChineseFont;
        private static bool triedLoadChinese;

        public static bool IsChinese {
            get {
                var setting = RoomLoopCCTModule.Settings?.UiLanguage ?? UiLanguage.Auto;
                if (setting == UiLanguage.Chinese) return true;
                if (setting == UiLanguage.English) return false;

                string id = Dialog.Language?.Id ?? "";
                return id.StartsWith("schinese", StringComparison.OrdinalIgnoreCase)
                    || id.StartsWith("tchinese", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("chinese", StringComparison.OrdinalIgnoreCase);
            }
        }

        public static string T(string en, string zh) => IsChinese ? zh : en;

        private static bool ActiveFontHasChinese() {
            string id = Dialog.Language?.Id ?? "";
            return id.StartsWith("schinese", StringComparison.OrdinalIgnoreCase)
                || id.StartsWith("tchinese", StringComparison.OrdinalIgnoreCase)
                || id.Contains("chinese", StringComparison.OrdinalIgnoreCase);
        }

        private static PixelFont GetFontForCurrentText(string text) {
            if (!IsChinese || ActiveFontHasChinese() || !ContainsCjk(text)) {
                return ActiveFont.Font;
            }

            if (cachedChineseFont != null) return cachedChineseFont;

            if (!triedLoadChinese) {
                triedLoadChinese = true;
                try {
                    if (Dialog.Languages != null && Dialog.Languages.TryGetValue("schinese", out var zhLang)) {
                        if (zhLang.Font != null) {
                            cachedChineseFont = zhLang.Font;
                        } else if (!string.IsNullOrEmpty(zhLang.FontFace)) {
                            cachedChineseFont = Fonts.Get(zhLang.FontFace) ?? Fonts.Load(zhLang.FontFace);
                        }
                    }
                    cachedChineseFont ??= Fonts.Get("chinese") ?? Fonts.Load("chinese");
                } catch (Exception ex) {
                    Logger.Log(LogLevel.Warn, "RoomLoopCCT", $"Could not load Chinese fallback font: {ex.Message}");
                }
            }

            return cachedChineseFont ?? ActiveFont.Font;
        }

        private static bool ContainsCjk(string s) {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                if ((c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3000 && c <= 0x303F) || (c >= 0xFF00 && c <= 0xFFEF)) {
                    return true;
                }
            }
            return false;
        }

        private static PixelFontSize GetFontSize(PixelFont font, out float scaleMul) {
            if (font == null) {
                scaleMul = 1f;
                return ActiveFont.FontSize;
            }
            // Match ActiveFont's base size (usually 64f) so layout stays identical across languages
            float baseSize = ActiveFont.BaseSize > 0 ? ActiveFont.BaseSize : 64f;
            var size = font.Get(baseSize);
            if (size == null) {
                scaleMul = 1f;
                return ActiveFont.FontSize;
            }
            scaleMul = size.Size > 0 ? baseSize / size.Size : 1f;
            return size;
        }

        public static Vector2 Measure(string text) {
            if (string.IsNullOrEmpty(text)) return Vector2.Zero;
            var font = GetFontForCurrentText(text);
            if (font == ActiveFont.Font) return ActiveFont.Measure(text);
            var size = GetFontSize(font, out float mul);
            return size.Measure(text) * mul;
        }

        public static void Draw(string text, Vector2 position, Vector2 justify, Vector2 scale, Color color) {
            if (string.IsNullOrEmpty(text)) return;
            var font = GetFontForCurrentText(text);
            if (font == ActiveFont.Font) {
                ActiveFont.Draw(text, position, justify, scale, color);
                return;
            }
            var size = GetFontSize(font, out float mul);
            size.Draw(text, position, justify, scale * mul, color);
        }

        public static void DrawOutline(string text, Vector2 position, Vector2 justify, Vector2 scale, Color color, float stroke, Color strokeColor) {
            if (string.IsNullOrEmpty(text)) return;
            var font = GetFontForCurrentText(text);
            if (font == ActiveFont.Font) {
                ActiveFont.DrawOutline(text, position, justify, scale, color, stroke, strokeColor);
                return;
            }
            var size = GetFontSize(font, out float mul);
            size.DrawOutline(text, position, justify, scale * mul, color, stroke, strokeColor);
        }
    }
}
