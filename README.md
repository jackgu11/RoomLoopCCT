# RoomLoopCCT

基于 **Everest (`net8.0`)** 开发的《蔚蓝》(Celeste) 练习与数据可视化 Mod（当前版本：**v1.4.6**）。

A Celeste (Everest `net8.0`) code mod for fast room-range looping and live Consistency Tracker (CCT) data visualization.

## 主要功能 / Features

- **一键设置首尾房间 & 自动循环传送**
  - 在 `F6` 调试地图中悬停房间按 **`G`**（可在设置中重绑）依次选择起点（`START`）与终点（`END`），支持单房循环（`Start == End` 防双倍计数）。
  - 调试地图与原版 `Engine.ScreenMatrix` 像素对齐，显示 `START → END` 方向箭头与 CCT 热力图（按 **`C`** 开关）。
  - 设置或切换 Loop 后自动传送到起点房间（`AutoTeleportOnLoopSet`）。
  - 支持两种触发时机：`OnEnterEnd`（进入终点即传）与 `OnLeaveEnd`（通关离开终点时传）。
  - 支持设置循环中**死亡复活位置**：留在当前房间（`CurrentRoom`）或直接传回起点（`StartRoom`）。
  - **吃心继续循环**（`LoopOnHeartCollect`）：最后一个 CP 或含水晶心的终点房间吃心后直接计为完成并回到起点，不退出结算，且水晶心会在下一轮重新刷新。
  - 跨房间重载前自动清理 `Player.triggersInside` 并带 `LevelLoader` 兜底，避免原版 `CameraTargetTrigger.OnLeave` 空引用崩溃。

- **多 Segment / Profile 自由切换（类似 CCT）**
  - 常驻 **`CUSTOM`** 自定义循环，切换其他分段不会覆盖你的起终点。
  - 自动生成章节 **Checkpoint 分段 Loop**（优先读取 CCT `paths/*.json`，无则回退读取地图自身 `ModeProperties.Checkpoints`），并可一键保存为命名分段。
  - 只读导入 CCT 路径文件中的全部 Segment 预设。
  - 默认按 **`[` / `]`** 一键切换（已修复 `ConsumePress` 防跳过）。

- **循环实时统计 & 可视化仪表盘**
  - **`#a-b` 循环计数**：`a` 为第几次循环，`b` 为当前循环的第几次尝试（死亡递增 `b`，完成递增 `a` 并重置 `b=1`）。
  - **`(a/b)` 房间进度**：迷你 HUD 与仪表盘顶部严格按当前激活的 CP / Loop 显示当前房间序号与总房数。
  - **实时重新统计**：设置循环后，通过率、连续通过次数（Streak）、最佳记录、死亡次数、尝试矩阵、Rolling-5 趋势与循环历史均从零重新统计（按 **`A`** 可在循环实时数据与 CCT 历史数据间切换）。
  - **连续通过提示音效**：达成目标连续通过次数时播放原版 FMOD 音效（`Strawberry / SeedComplete / Secret / Checkpoint / Goldberry`）。
  - **迷你 HUD & 可视化仪表盘 (`F8`)**：
    - 迷你 HUD 支持四角预设、X/Y 百分比滑块、缩放及**暂停/按住 `Alt` 拖拽移动**，调整设置时提供实时预览。
    - 仪表盘新增**每次循环死亡次数柱状图**与尝试矩阵 **`Deaths / 死亡` 列**，支持 **`F11`** 循环切换 5 种视图模式（完整 / 简洁 / 纯柱状图 / 纯矩阵 / 纯详情）。
    - 支持 `Auto` / `English` / `Chinese` 界面语言切换（英文游戏环境下强制中文会自动回退加载内置中文字体）。
    - 支持可调节时间格式（`Auto / Seconds / MinutesSeconds / HoursMinutesSeconds / Hidden`）与 Toast 时长。

- **仿 CCT 多层折叠设置菜单**
  - 使用 `TextMenuExt.SubMenu` 按模块分层整理（`循环分段管理`、`循环与传送设置`、`连续通过提示设置`、`游戏内小窗口设置`、`图表、热力图与语言` 及 Everest 原生独立 `按键配置` 页面）。

## 常用操作 / Controls

### 调试地图 (`F6` / `Tab`)
- **`G`**：一键选起终点（第 1 下 `START`，第 2 下 `END`）
- **`[` / `]`**：切换上一个 / 下一个 Loop 分段
- **`C`**：开关 CCT 热力图
- **`L`**：开关自动循环传送
- **`X`**：清除 `CUSTOM` 起终点

### 游戏内（均可在 Mod Options 重新绑定）
- **`F8`**：开关 CCT 可视化仪表盘（内含 `←/→`/滚轮翻页、`A` 切换数据源/范围、`R` 刷新、点击柱子切换详情）
- **`F11`**：切换图表视图模式
- **`F7`**：开关自动循环传送 | **`F9`**：刷新 CCT 数据 | **`F10`**：切换统计窗口（`L5 / L10 / L20 / ALL`）
- **`[` / `]`**：切换 Loop 分段 | **`C`**：开关 F6 热力图
- **小窗口拖拽**：暂停时或按住 **`Alt`** 左键拖动迷你 HUD

### 调试控制台 (`~`) 命令
- `loop_profiles` / `loop_use <id|index>` / `loop_next` / `loop_prev`
- `loop_save <name>` / `loop_del <name>` / `loop_cp [on|off]` / `loop_gencp`
- `loop_pick [room]` / `loop_start [room]` / `loop_end [room]` / `loop_set <start> <end>` / `loop_clear`
- `loop_deathmode [current|start|toggle]` / `loop_toggle` / `loop_status`
- `cct_viz [on|off]` / `cct_refresh`

## 安装 / Installation

将 Release 中的 `RoomLoopCCT.zip` 放入 Celeste 的 `Mods/` 目录并启动游戏即可。

### 依赖 / Dependencies
- **Everest** `>= 1.4465.0`（.NET 8）
- **ConsistencyTracker** `>= 2.0.0`（可选，用于读取与实时合并 CCT 数据）

## 从源码构建 / Build from Source

```powershell
dotnet build "Source\RoomLoopCCT.csproj" -c Release
```

如 Celeste 不在默认路径 `D:\Steam\steamapps\common\Celeste`，可通过 MSBuild 参数指定：

```powershell
dotnet build "Source\RoomLoopCCT.csproj" -c Release -p:CelestePrefix="你的Celeste目录"
```

## License

MIT License
