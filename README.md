# POE2Radar

An external, mostly read-only **map/radar overlay for Path of Exile 2**.

It attaches to the PoE2 client, reads game state directly out of process memory (no injection, no
hooks), and draws a terrain + entity overlay on top of the game's map — plus an optional auto-flask
quality-of-life feature.

> ⚠️ **Use at your own risk.** This reads another process's memory and can send keystrokes to the
> game. Automating input may violate Path of Exile's Terms of Service and could put your account at
> risk. This is a personal/educational tool — you are responsible for how you use it.

## Features

- **Map overlay** — when the in-game map is open, draws the walkable-terrain mask + entity dots,
  projected player-centered onto the game's map.
- **Corner-map guidance route** — when the corner map (top-right minimap) is shown with the big map
  closed, the selected navigation target's A* guidance route is also drawn on the minimap, clipped
  to its panel. Only the route is drawn there; terrain, entity dots and labels stay big-map-only.
- **Entity radar** — alive enemies (red), NPCs, chests, area transitions, other players, and
  **POIs** (anything the game flags with a minimap icon) shown with a ring. Optional world-space
  **HP bars** over monsters.
- **Tile landmarks** — static features pulled from terrain tile data (boss arenas, area
  transitions, …), shown the moment you enter an area, with community-curated friendly names.
- **Atlas overlay** — on the open Atlas, highlights and labels nodes by content/map type, draws
  off-screen arrows to tracked maps, and auto-routes: shortest-hop route lines from where you are
  to every tracked tile, with hop counts. Track boss tiers (Deadly, Twinned, …), special maps
  (Citadels, Towers, Unique maps), and any content type; biome-coloured borders on tracked labels.
- **Loot values** — prices dropped items from poe.ninja and draws the value on the drop / its loot
  tag, including revealing what **unidentified uniques** are. Filter by category and value floor.
- **League reward values** — see what a reward is worth before you commit: value chips on every
  **Ritual** tribute-shop tile, a **Runeshape monolith's** best reward and rune count shown on the
  map *before* you open it, and prices on the **Runeforge** (Runeshape Combinations) panel.
- **Monster threat detection** — flags dangerous rare/magic monster mods and auras.
- **Navigation** — pick any landmark, POI, or entity as a destination and the overlay draws a
  smoothed A* route to it: on the in-game map when it's open, or as waypoints on the world ground
  when it's closed. Multi-select (each route its own color). Auto-nav patterns (e.g. the expedition
  encounter) re-acquire their target automatically in each new zone.
- **Customizable icons & display rules** — per-rule icon shape/color/size/opacity, editable live in
  the dashboard; drop your own `*.svg` into the `icons/` folder next to the exe to add or override
  any icon.
- **Auto-flask** (opt-in input) — presses the life/mana flask key below a Life, Energy Shield, or
  mana threshold (selectable). Hard-gated: only when PoE2 is the foreground window, with cooldowns
  and an **F8 kill-switch**.
- **Web dashboard** (`http://localhost:7777`, or **F12** in-game) — a local control panel: a
  searchable list of every entity/landmark you can click to navigate to, plus settings tabs (radar
  display + icon styling, monster HP bars, atlas tracking, loot-value pricing/league, monster-mod
  rules, auto-flask tuning). Served same-origin only; setting/navigation writes are loopback-gated.
  Read endpoints: `GET /state`, `/entities`, `/landmarks`, `/api/icons`.

## 界面语言 / Language

默认使用简体中文。按 **F12** 打开控制面板，点击右上角的 **English / 简体中文** 切换语言。
控制面板重新加载后回到当前标签页，覆盖层同步切换。也可以在启动前编辑
`config/radar_settings.json`，将 `language` 设为 `"zh-CN"` 或 `"en"`。

地标和异界地图支持中英文搜索。元数据、词缀 ID、地块路径和地图配色分组中的地图名称
仍使用原始匹配值。翻译只作用于显示，未收录的名称显示原文。译名与区域提示为社区参考，
并非官方本地化，也不改变游戏客户端语言或数据读取方式。

Simplified Chinese is the default. Press **F12** and select **English** in the dashboard header
to switch the dashboard and overlay. The choice is saved in `config/radar_settings.json`.
Matching keys and exported data keep their original values.

## 国服客户端（WeGame / ACE）支持

国服 `流放之路：降临`（`PathOfExile_x64.exe`，在 1.0.0.130 上验证）由 ACE 保护，
普通的 `OpenProcess(PROCESS_VM_READ)` 会被拒绝。当前分支增加了内存读取回退与国服字段布局：

- `ProcessHandle` 在正常进程读取失败时回退到已加载的 `\\.\MiniDrv` 内核读取设备；
  查询句柄使用 `PROCESS_QUERY_LIMITED_INFORMATION`，`VirtualQueryEx` / VAD 枚举继续可用。
- 检测到 WeGame/rail_apps 客户端时自动切换 `GameLayout` 国服布局；也可用 `--cn` 强制。
- 国服 `AreaInstance` 从 `ServerData/LocalPlayers` 开始的字段整体比国际服偏移 `+0x18`：
  `ServerData 0x5E0`、`LocalPlayers 0x5E8`、`AwakeEntities 0x768`、
  `SleepingEntities 0x778`、`InstanceSequence 0x8F8`、`TerrainMetadata 0x958`。
  `AreaInfo`、实体/组件、地形内部布局、地图 UI 元素偏移与 1.0 国际服一致。
- AOB 扫描同时接受主模块为 `MEM_IMAGE` 或 `MEM_MAPPED` 的可执行页（国服主模块是
  `MEM_MAPPED`）。
- 右上角小地图显示时，overlay 会在小地图面板内**只绘制当前选中目标的自动寻路指引路线**；
  大地图打开时仍绘制完整雷达（地形、实体、地标和路线）。
- 已用 `POE2Radar.Research --smoke` 与 `--chain` 在国服客户端验证区域、地形、实体、
  本地玩家和地图 UI；overlay 日志显示 `内存读取：MiniDrv（国服布局）`，并能在游戏内
  绘制地图轮廓、地标和实体点。

### 启动国服雷达

1. 进入游戏区域（不要在登录或选角界面），让角色可移动。
2. 为了读取 ACE 保护的进程，MiniDrv 必须已加载。重启后请在项目根目录或解压目录
   **以管理员身份运行 `Start-POE2Radar-CN.cmd`**：
   - 脚本会自动提升权限并调用 `tools/cn_bootstrap.py`；
   - 加载签名的 ThrottleStop 驱动（临时服务 `TSDrv3`），通过 Superfetch PFN 找到
     `ci.dll!g_CiOptions` 的物理页，临时把 `0x6` 写成 `0x0`；
   - 加载 `MiniDrv` 后立即恢复 `g_CiOptions=0x6`，随后启动
     `POE2Radar.Overlay.exe --cn`；
   - 雷达退出时停止并删除脚本自己创建的服务。
3. 已有 `\\.\MiniDrv` 设备时也可以直接以管理员身份运行：

   ```powershell
   POE2Radar.Overlay.exe --cn
   ```

`tools/cn_driver/` 中的驱动文件与 `tools/cn_bootstrap.py` 仅用于本机国服内存后端；
需要 Python 3（`capstone` 可选，缺失时使用已验证的 Windows 10 19045 `ci.dll` 偏移）。
若你的系统更新后 `ci.dll` 布局变化，脚本会拒绝修改而不是盲写。

## Download (no build required)

Grab the latest **`POE2Radar-vX.Y.Z-win-x64.zip`** from the
[Releases page](https://github.com/Sikaka/POE2Radar/releases), unzip, and run `POE2Radar.Overlay.exe`
**as Administrator** (reading another process's memory requires it) with PoE2 already running.
The build is self-contained — no .NET install needed.

Notes:
- Windows SmartScreen may warn about an unsigned exe (expected for a community tool) — "More info →
  Run anyway".
- Antivirus may flag it because it reads game memory and (optionally) sends keystrokes; that's
  inherent to what the tool does.

## Build from source

Requires the **.NET 10 SDK**, Windows x64.

```
dotnet build POE2Radar.slnx
# launch with PoE2 already running and you in a zone:
src\POE2Radar.Overlay\bin\Debug\net10.0-windows\POE2Radar.Overlay.exe
```

Reading another process generally requires running the overlay **as Administrator**.

To **exit**: right-click the **POE2Radar system-tray icon → Exit**, or press **F9** (or close the
console window).

Hotkeys: **F8** toggles auto-flask; **F9** quits; **F12** opens the web dashboard; **F6** routes to
the nearest landmark/POI and **F7** clears routes; **F10** (with the Atlas open) inspects the
hovered tile and sets a route start/end. All other settings live in the dashboard (no calibration
hotkeys, to avoid accidental presses).

## Architecture

Three projects:

- `src/POE2Radar.Core` — memory plumbing (`OpenProcess` + `ReadProcessMemory`), the PoE2 offset
  table (`Game/Poe2Offsets.cs`), and the live read layer (`Game/Poe2Live.cs`).
- `src/POE2Radar.Overlay` — the radar `.exe`: attaches, AOB-resolves the game roots, runs the tick
  loop, renders the Direct2D overlay, serves the API, and (opt-in) drives auto-flask input.
- `src/POE2Radar.Research` — dev-time offset discovery/validation tools (AOB scan, HP value-scan,
  entity/tile/UI probes, an area-change watcher). Never linked into the overlay binary.

## Offsets & patches

PoE2 memory offsets drift with game patches. Validated offsets live in `Game/Poe2Offsets.cs`
(each marked `✓` when confirmed live). After a patch that breaks reads, use the `POE2Radar.Research`
probes to re-discover them. There is no live oracle for PoE2, so validation is value-scan / manual.

## Credits

Memory-layout research and the AOB approach draw heavily on the open-source **GameHelper2** project
(its `GameOffsets` were the starting reference for PoE2's struct shapes). GameHelper2 is not
redistributed here; only independently re-validated offset values are recorded in this repo.

## License

MIT — see [LICENSE](LICENSE).
