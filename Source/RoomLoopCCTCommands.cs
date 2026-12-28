using System;
using Celeste.Mod.RoomLoopCCT.Data;
using Celeste.Mod.RoomLoopCCT.Features;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.RoomLoopCCT {
    public static class RoomLoopCCTCommands {
        private static LoopManager Loops => RoomLoopCCTModule.Loops;
        private static CCTDataService CCT => RoomLoopCCTModule.CCTData;

        [Command("loop_pick", "Single-step picker: 1st call sets CUSTOM Start, 2nd call sets CUSTOM End")]
        public static void CmdLoopPick(string roomName = null) {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            string target = string.IsNullOrWhiteSpace(roomName) ? lvl.Session.Level : roomName.Trim();
            if (lvl.Session.MapData.Get(target) == null) {
                Engine.Commands.Log($"Room '{target}' not found in current chapter.", Color.Red);
                return;
            }
            Loops.PickRoomSingleButton(lvl.Session.Area, target);
            Engine.Commands.Log(Loops.ToastMessage ?? $"Picked {target}", Color.LightGreen);
        }

        [Command("loop_start", "Set the CUSTOM loop start room (defaults to current room)")]
        public static void CmdLoopStart(string roomName = null) {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            string target = string.IsNullOrWhiteSpace(roomName) ? lvl.Session.Level : roomName.Trim();
            if (lvl.Session.MapData.Get(target) == null) {
                Engine.Commands.Log($"Room '{target}' not found in current chapter.", Color.Red);
                return;
            }
            Loops.SetStartRoom(lvl.Session.Area, target);
            Engine.Commands.Log($"CUSTOM START set to: {target}", Color.LightGreen);
        }

        [Command("loop_end", "Set the CUSTOM loop end room (defaults to current room)")]
        public static void CmdLoopEnd(string roomName = null) {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            string target = string.IsNullOrWhiteSpace(roomName) ? lvl.Session.Level : roomName.Trim();
            if (lvl.Session.MapData.Get(target) == null) {
                Engine.Commands.Log($"Room '{target}' not found in current chapter.", Color.Red);
                return;
            }
            Loops.SetEndRoom(lvl.Session.Area, target);
            Engine.Commands.Log($"CUSTOM END set to: {target}", Color.Salmon);
        }

        [Command("loop_set", "Set both CUSTOM start and end rooms: loop_set <startRoom> <endRoom>")]
        public static void CmdLoopSet(string startRoom, string endRoom) {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            if (lvl.Session.MapData.Get(startRoom) == null || lvl.Session.MapData.Get(endRoom) == null) {
                Engine.Commands.Log("One or both room names were not found in current chapter.", Color.Red);
                return;
            }
            Loops.SetStartRoom(lvl.Session.Area, startRoom);
            Loops.SetEndRoom(lvl.Session.Area, endRoom);
            Engine.Commands.Log($"CUSTOM Loop set: {startRoom} -> {endRoom}", Color.LightGreen);
        }

        [Command("loop_clear", "Clear CUSTOM start/end loop rooms for the current chapter")]
        public static void CmdLoopClear() {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            Loops.ClearRooms(lvl.Session.Area);
            Engine.Commands.Log("CUSTOM loop cleared.", Color.Gold);
        }

        [Command("loop_profiles", "List all loop profiles (CUSTOM, Saved segments, Checkpoints, CCT segments)")]
        public static void CmdLoopProfiles() {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            CCT.EnsureChapterLoaded(lvl.Session.Area, lvl.Session.MapData, forceReload: false);
            var active = Loops.GetActiveProfile(lvl.Session.Area, out int activeIdx, out var profiles);
            for (int i = 0; i < profiles.Count; i++) {
                var p = profiles[i];
                string mark = i == activeIdx ? "*" : " ";
                string range = p.IsValid ? $"{p.StartRoom} -> {p.EndRoom}" : "(unset)";
                Engine.Commands.Log($"{mark} [{i}] {p.Id,-14} | {p.Label,-16} | {range}", i == activeIdx ? Color.LightGreen : Color.White);
            }
        }

        [Command("loop_use", "Switch active loop profile by index or id (e.g. loop_use custom, loop_use cp:0, loop_use 1)")]
        public static void CmdLoopUse(string idOrIndex) {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            CCT.EnsureChapterLoaded(lvl.Session.Area, lvl.Session.MapData, forceReload: false);
            var profiles = Loops.GetProfiles(lvl.Session.Area);
            if (int.TryParse(idOrIndex, out int idx) && idx >= 0 && idx < profiles.Count) {
                Loops.SetActiveProfile(lvl.Session.Area, profiles[idx].Id);
                Engine.Commands.Log($"Active profile: {profiles[idx].Label}", Color.Cyan);
                return;
            }
            Loops.SetActiveProfile(lvl.Session.Area, idOrIndex);
            Engine.Commands.Log(Loops.ToastMessage ?? $"Switched to {idOrIndex}", Color.Cyan);
        }

        [Command("loop_next", "Switch to next loop profile")]
        public static void CmdLoopNext() {
            if (Engine.Scene is not Level lvl) return;
            Loops.CycleProfile(lvl.Session.Area, +1);
            Engine.Commands.Log(Loops.ToastMessage ?? "Switched", Color.Cyan);
        }

        [Command("loop_prev", "Switch to previous loop profile")]
        public static void CmdLoopPrev() {
            if (Engine.Scene is not Level lvl) return;
            Loops.CycleProfile(lvl.Session.Area, -1);
            Engine.Commands.Log(Loops.ToastMessage ?? "Switched", Color.Cyan);
        }

        [Command("loop_save", "Save current CUSTOM loop as a named segment: loop_save <name>")]
        public static void CmdLoopSave(string name) {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            if (Loops.SaveCustomAsSegment(lvl.Session.Area, name)) {
                Engine.Commands.Log($"Saved segment '{name}'", Color.LightGreen);
            } else {
                Engine.Commands.Log(Loops.ToastMessage ?? "Failed to save segment", Color.Red);
            }
        }

        [Command("loop_del", "Delete a saved named segment: loop_del <name>")]
        public static void CmdLoopDel(string name) {
            if (Engine.Scene is not Level lvl) return;
            if (Loops.DeleteSavedSegment(lvl.Session.Area, name)) {
                Engine.Commands.Log($"Deleted segment '{name}'", Color.Gold);
            } else {
                Engine.Commands.Log($"Segment '{name}' not found.", Color.OrangeRed);
            }
        }

        [Command("loop_cp", "Enable/disable auto checkpoint loops for current chapter: loop_cp on|off")]
        public static void CmdLoopCp(string state = null) {
            if (Engine.Scene is not Level lvl) return;
            var cfg = RoomLoopCCTModule.Settings.GetOrCreateChapterConfig(CCTDataService.GetChapterUID(lvl.Session.Area));
            if (string.Equals(state, "on", StringComparison.OrdinalIgnoreCase)) cfg.EnableCheckpointLoops = true;
            else if (string.Equals(state, "off", StringComparison.OrdinalIgnoreCase)) cfg.EnableCheckpointLoops = false;
            else cfg.EnableCheckpointLoops = !cfg.EnableCheckpointLoops;
            RoomLoopCCTModule.Instance.SaveSettings();
            Engine.Commands.Log($"Checkpoint loops (this chapter) = {cfg.EnableCheckpointLoops}", Color.Cyan);
        }

        [Command("loop_gencp", "Generate and save all checkpoint loops into mod settings")]
        public static void CmdLoopGenCp() {
            if (Engine.Scene is not Level lvl) return;
            int n = Loops.GenerateCheckpointSegments(lvl.Session.Area);
            Engine.Commands.Log($"Generated {n} checkpoint loops.", Color.LightGreen);
        }

        [Command("loop_toggle", "Toggle automatic loop teleport ON/OFF")]
        public static void CmdLoopToggle() {
            RoomLoopCCTModule.Settings.LoopEnabled = !RoomLoopCCTModule.Settings.LoopEnabled;
            RoomLoopCCTModule.Instance.SaveSettings();
            bool on = RoomLoopCCTModule.Settings.LoopEnabled;
            Loops.ShowToast($"Loop: {(on ? "ON" : "OFF")}", on ? Color.LightGreen : Color.Orange);
            Engine.Commands.Log($"Loop Enabled = {on}", on ? Color.LightGreen : Color.Orange);
        }

        [Command("loop_deathmode", "Set death respawn behavior in loop: loop_deathmode current|start|toggle")]
        public static void CmdLoopDeathMode(string mode = "toggle") {
            var s = RoomLoopCCTModule.Settings;
            if (string.Equals(mode, "start", StringComparison.OrdinalIgnoreCase)) s.DeathRespawnMode = LoopDeathRespawnMode.StartRoom;
            else if (string.Equals(mode, "current", StringComparison.OrdinalIgnoreCase)) s.DeathRespawnMode = LoopDeathRespawnMode.CurrentRoom;
            else {
                Loops.ToggleDeathRespawnMode();
                Engine.Commands.Log($"DeathRespawnMode = {s.DeathRespawnMode}", Color.Cyan);
                return;
            }
            RoomLoopCCTModule.Instance.SaveSettings();
            Engine.Commands.Log($"DeathRespawnMode = {s.DeathRespawnMode}", Color.Cyan);
        }

        [Command("loop_status", "Show current active loop profile and CCT summary")]
        public static void CmdLoopStatus() {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            CCT.EnsureChapterLoaded(lvl.Session.Area, lvl.Session.MapData, forceReload: false);
            var active = Loops.GetActiveProfile(lvl.Session.Area, out int idx, out var all);
            var rooms = CCT.GetRoomsForScope(RoomLoopCCTModule.Settings.DataScope, active?.StartRoom, active?.EndRoom, out string scopeLabel, out _, out _, out _);
            var sum = CCTDataService.ComputeSummary(rooms, RoomLoopCCTModule.Settings.RateWindow);

            Engine.Commands.Log($"Chapter: {CCT.ChapterDisplayName} | Source: {CCT.DataSourceLabel} | Scope: {scopeLabel}", Color.Cyan);
            Engine.Commands.Log($"Profile [{idx + 1}/{all.Count}]: {active?.Label} ({active?.StartRoom ?? "(unset)"} -> {active?.EndRoom ?? "(unset)"}) | Enabled: {RoomLoopCCTModule.Settings.LoopEnabled}", Color.White);
            Engine.Commands.Log($"Loops: {Loops.LoopCount} | Deaths: {Loops.LoopDeaths} | Best: {(Loops.BestLoopSeconds > 0 ? $"{Loops.BestLoopSeconds:0.0}s" : "--")}", Color.White);
            Engine.Commands.Log($"CCT ({DebugMapOverlay.WindowLabel(RoomLoopCCTModule.Settings.RateWindow)}): Clear={CCTDataService.FormatRate(sum.ClearChance)} Avg={CCTDataService.FormatRate(sum.AverageRate)} Weakest={sum.WeakestRoom?.RoomName ?? "--"} GDeaths={sum.TotalGoldenDeaths}", Color.LightGreen);
        }

        [Command("cct_viz", "Toggle the CCT visualization dashboard overlay")]
        public static void CmdCctViz(string state = null) {
            if (string.Equals(state, "on", StringComparison.OrdinalIgnoreCase)) RoomLoopCCTModule.Dashboard.Open();
            else if (string.Equals(state, "off", StringComparison.OrdinalIgnoreCase)) RoomLoopCCTModule.Dashboard.Close();
            else RoomLoopCCTModule.Dashboard.Toggle();
            Engine.Commands.Log($"CCT Dashboard Open = {RoomLoopCCTModule.Dashboard.IsOpen}", Color.Cyan);
        }

        [Command("cct_refresh", "Force reload Consistency Tracker JSON files from disk")]
        public static void CmdCctRefresh() {
            if (Engine.Scene is not Level lvl) {
                Engine.Commands.Log("Must be inside a level.", Color.Red);
                return;
            }
            CCT.ForceRefresh(lvl.Session.Area, lvl.Session.MapData);
            Engine.Commands.Log($"Reloaded CCT data ({CCT.DataSourceLabel}): {CCT.OrderedRooms.Count} seg rooms / {CCT.AllChapterRooms.Count} total / {CCT.CheckpointRanges.Count} CPs.", Color.Cyan);
        }
    }
}
