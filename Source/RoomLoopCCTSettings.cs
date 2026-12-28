using System;
using System.Collections.Generic;
using Celeste.Mod.RoomLoopCCT.Data;
using Microsoft.Xna.Framework.Input;

namespace Celeste.Mod.RoomLoopCCT {
    public enum LoopTriggerMode {
        OnEnterEnd,
        OnLeaveEnd
    }

    public enum LoopDeathRespawnMode {
        CurrentRoom,
        StartRoom
    }

    public enum MiniHudAnchor {
        TopRight,
        TopLeft,
        BottomRight,
        BottomLeft,
        Custom
    }

    public enum TimeDisplayFormat {
        Auto,
        Seconds,
        MinutesSeconds,
        HoursMinutesSeconds,
        Hidden
    }

    public enum UiLanguage {
        Auto,
        English,
        Chinese
    }

    public enum StreakRepeatMode {
        EveryMultiple,
        ExactOnly
    }

    public enum StreakSoundType {
        Strawberry,
        SeedComplete,
        Secret,
        Checkpoint,
        Goldberry
    }

    public enum DashboardViewMode {
        Full,
        KpiAndBars,
        BarOnly,
        MatrixOnly,
        DetailOnly
    }

    public class SavedLoopSegment {
        public string Name { get; set; }
        public string StartRoom { get; set; }
        public string EndRoom { get; set; }
    }

    public class ChapterLoopConfig {
        /// <summary>Persistent Custom loop start room (always preserved when switching profiles).</summary>
        public string StartRoom { get; set; }
        /// <summary>Persistent Custom loop end room (always preserved when switching profiles).</summary>
        public string EndRoom { get; set; }
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Active profile ID: "custom", "cp:{index}", "cct:{index}", or "saved:{name}".
        /// </summary>
        public string ActiveProfileId { get; set; } = "custom";

        /// <summary>Whether auto-generated checkpoint loops are shown and switchable for this chapter.</summary>
        public bool EnableCheckpointLoops { get; set; } = true;

        /// <summary>User-saved named segments (CCT-style custom segments).</summary>
        public List<SavedLoopSegment> SavedSegments { get; set; } = new();
    }

    public class RoomLoopCCTSettings : EverestModuleSettings {
        // ---------- Language & Loop UX ----------
        [SettingName("MODOPTIONS_ROOMLOOPCCT_UILANGUAGE")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_UILANGUAGE_DESC")]
        public UiLanguage UiLanguage { get; set; } = UiLanguage.Auto;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_AUTOTPSET")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_AUTOTPSET_DESC")]
        public bool AutoTeleportOnLoopSet { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_LOOPSTATSMODE")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_LOOPSTATSMODE_DESC")]
        public bool PreferLoopSessionStats { get; set; } = true;

        // ---------- Streak Sound ----------
        [SettingName("MODOPTIONS_ROOMLOOPCCT_STREAKSFX")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_STREAKSFX_DESC")]
        public bool EnableStreakSound { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_STREAKMILESTONE")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_STREAKMILESTONE_DESC")]
        [SettingRange(1, 50)]
        public int StreakMilestone { get; set; } = 5;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_STREAKREPEAT")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_STREAKREPEAT_DESC")]
        public StreakRepeatMode StreakRepeatMode { get; set; } = StreakRepeatMode.EveryMultiple;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_STREAKSOUND")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_STREAKSOUND_DESC")]
        public StreakSoundType StreakSound { get; set; } = StreakSoundType.Strawberry;

        // ---------- Loop settings ----------
        [SettingName("MODOPTIONS_ROOMLOOPCCT_ENABLED")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_ENABLED_DESC")]
        public bool LoopEnabled { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_TRIGGERMODE")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_TRIGGERMODE_DESC")]
        public LoopTriggerMode TriggerMode { get; set; } = LoopTriggerMode.OnEnterEnd;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_DEATHRESPAWN")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_DEATHRESPAWN_DESC")]
        public LoopDeathRespawnMode DeathRespawnMode { get; set; } = LoopDeathRespawnMode.CurrentRoom;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_TELEPORTDELAY")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_TELEPORTDELAY_DESC")]
        [SettingRange(0, 30)]
        public int TeleportDelayTenths { get; set; } = 2;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_USEWIPE")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_USEWIPE_DESC")]
        public bool UseScreenWipe { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_TRIGGERONDEBUG")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_TRIGGERONDEBUG_DESC")]
        public bool TriggerOnDebugTeleport { get; set; } = false;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_LOOPONHEART")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_LOOPONHEART_DESC")]
        public bool LoopOnHeartCollect { get; set; } = true;

        // ---------- Toast & Time display ----------
        [SettingName("MODOPTIONS_ROOMLOOPCCT_SHOWTOAST")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_SHOWTOAST_DESC")]
        public bool ShowLoopToast { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_TOASTDURATION")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_TOASTDURATION_DESC")]
        [SettingRange(5, 100)]
        public int ToastDurationTenths { get; set; } = 22;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_TIMEFORMAT")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_TIMEFORMAT_DESC")]
        public TimeDisplayFormat TimeFormat { get; set; } = TimeDisplayFormat.Auto;

        // ---------- Mini HUD position & scale ----------
        [SettingName("MODOPTIONS_ROOMLOOPCCT_SHOWMINIHUD")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_SHOWMINIHUD_DESC")]
        public bool ShowMiniHud { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_MINIHUDANCHOR")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_MINIHUDANCHOR_DESC")]
        public MiniHudAnchor MiniHudAnchor { get; set; } = MiniHudAnchor.TopRight;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_MINIHUDX")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_MINIHUDX_DESC")]
        [SettingRange(0, 100)]
        public int MiniHudPosXPercent { get; set; } = 98;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_MINIHUDY")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_MINIHUDY_DESC")]
        [SettingRange(0, 100)]
        public int MiniHudPosYPercent { get; set; } = 3;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_MINIHUDSCALE")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_MINIHUDSCALE_DESC")]
        [SettingRange(60, 150)]
        public int MiniHudScalePercent { get; set; } = 100;

        // ---------- CCT & Dashboard options ----------
        [SettingName("MODOPTIONS_ROOMLOOPCCT_SHOWDEBUGCCT")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_SHOWDEBUGCCT_DESC")]
        public bool ShowDebugMapCCT { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_RATEWINDOW")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_RATEWINDOW_DESC")]
        public RateWindow RateWindow { get; set; } = RateWindow.Last10;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_SCOPE")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_SCOPE_DESC")]
        public DashboardScope DataScope { get; set; } = DashboardScope.Auto;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_VIEWMODE")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_VIEWMODE_DESC")]
        public DashboardViewMode ViewMode { get; set; } = DashboardViewMode.Full;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_SHOWKPI")]
        public bool ShowKpiCards { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_SHOWMATRIX")]
        public bool ShowAttemptMatrix { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_SHOWDETAIL")]
        public bool ShowRoomDetail { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_SHOWSESSIONHIST")]
        public bool ShowSessionHistory { get; set; } = true;

        [SettingName("MODOPTIONS_ROOMLOOPCCT_ENABLECPS")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_ENABLECPS_DESC")]
        public bool EnableCheckpointLoopsGlobal { get; set; } = true;

        // ---------- Key Bindings ----------
        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYDEBUGPICK")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_KEYDEBUGPICK_DESC")]
        [DefaultButtonBinding((Buttons)0, Keys.G)]
        public ButtonBinding DebugPickRoomKey { get; set; } = new((Buttons)0, Keys.G);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYMARKCURRENT")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_KEYMARKCURRENT_DESC")]
        public ButtonBinding MarkCurrentRoomKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYDEBUGHEATMAP")]
        [SettingSubText("MODOPTIONS_ROOMLOOPCCT_KEYDEBUGHEATMAP_DESC")]
        [DefaultButtonBinding((Buttons)0, Keys.C)]
        public ButtonBinding ToggleDebugHeatmapKey { get; set; } = new((Buttons)0, Keys.C);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYPREVPROFILE")]
        [DefaultButtonBinding((Buttons)0, Keys.OemOpenBrackets)]
        public ButtonBinding PrevProfileKey { get; set; } = new((Buttons)0, Keys.OemOpenBrackets);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYNEXTPROFILE")]
        [DefaultButtonBinding((Buttons)0, Keys.OemCloseBrackets)]
        public ButtonBinding NextProfileKey { get; set; } = new((Buttons)0, Keys.OemCloseBrackets);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYTOGGLEDASH")]
        [DefaultButtonBinding((Buttons)0, Keys.F8)]
        public ButtonBinding ToggleDashboardKey { get; set; } = new((Buttons)0, Keys.F8);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYCYCLEVIEW")]
        [DefaultButtonBinding((Buttons)0, Keys.F11)]
        public ButtonBinding CycleDashboardViewKey { get; set; } = new((Buttons)0, Keys.F11);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYTOGGLELOOP")]
        [DefaultButtonBinding((Buttons)0, Keys.F7)]
        public ButtonBinding ToggleLoopKey { get; set; } = new((Buttons)0, Keys.F7);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYTOGGLEDEATHRESPAWN")]
        public ButtonBinding ToggleDeathRespawnKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYREFRESH")]
        [DefaultButtonBinding((Buttons)0, Keys.F9)]
        public ButtonBinding RefreshCCTKey { get; set; } = new((Buttons)0, Keys.F9);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYCYCLEWINDOW")]
        [DefaultButtonBinding((Buttons)0, Keys.F10)]
        public ButtonBinding CycleWindowKey { get; set; } = new((Buttons)0, Keys.F10);

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYCYCLESCOPE")]
        public ButtonBinding CycleScopeKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYCYCLETIME")]
        public ButtonBinding CycleTimeFormatKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYTOGGLEKPI")]
        public ButtonBinding ToggleKpiKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYTOGGLEMATRIX")]
        public ButtonBinding ToggleMatrixKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYTOGGLEDETAIL")]
        public ButtonBinding ToggleDetailKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYTOGGLEMINIHUD")]
        public ButtonBinding ToggleMiniHudKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingName("MODOPTIONS_ROOMLOOPCCT_KEYRESETLOOP")]
        public ButtonBinding ResetLoopStatsKey { get; set; } = new((Buttons)0, Array.Empty<Keys>());

        [SettingIgnore]
        public Dictionary<string, ChapterLoopConfig> ChapterConfigs { get; set; } = new();

        public ChapterLoopConfig GetChapterConfig(string chapterUID) {
            if (string.IsNullOrEmpty(chapterUID) || ChapterConfigs == null) return null;
            if (ChapterConfigs.TryGetValue(chapterUID, out var exact)) return exact;
            foreach (var kv in ChapterConfigs) {
                if (string.Equals(kv.Key, chapterUID, StringComparison.OrdinalIgnoreCase)) {
                    return kv.Value;
                }
            }
            return null;
        }

        public ChapterLoopConfig GetOrCreateChapterConfig(string chapterUID) {
            if (ChapterConfigs == null) ChapterConfigs = new();
            foreach (var kv in ChapterConfigs) {
                if (string.Equals(kv.Key, chapterUID, StringComparison.OrdinalIgnoreCase)) {
                    return kv.Value;
                }
            }
            var cfg = new ChapterLoopConfig();
            ChapterConfigs[chapterUID] = cfg;
            return cfg;
        }

        public void ClearChapterConfig(string chapterUID) {
            if (string.IsNullOrEmpty(chapterUID) || ChapterConfigs == null) return;
            string foundKey = null;
            foreach (var kv in ChapterConfigs) {
                if (string.Equals(kv.Key, chapterUID, StringComparison.OrdinalIgnoreCase)) {
                    foundKey = kv.Key;
                    break;
                }
            }
            if (foundKey != null) ChapterConfigs.Remove(foundKey);
        }
    }
}
