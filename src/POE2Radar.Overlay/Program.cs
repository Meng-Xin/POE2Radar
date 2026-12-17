using System.ComponentModel;
using POE2Radar.Core;
using POE2Radar.Core.Game;
using POE2Radar.Overlay;
using POE2Radar.Overlay.Config;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var settings = RadarSettings.Load();
var zh = settings.Chinese;

Console.WriteLine(zh ? "POE2Radar — 地图与雷达覆盖层" : "POE2Radar — map/radar overlay");
Console.WriteLine("=============================");

var pidIndex = Array.IndexOf(args, "--pid");
if (pidIndex >= 0 && (pidIndex + 1 == args.Length || !int.TryParse(args[pidIndex + 1], out _)))
{
    Console.Error.WriteLine(zh ? "--pid 需要指定数字形式的游戏进程 ID。" : "--pid requires a numeric game process ID.");
    return 1;
}

ProcessHandle? attachedProcess;
try
{
    attachedProcess = pidIndex < 0
        ? ProcessHandle.AttachToPoE()
        : ProcessHandle.AttachToProcess(int.Parse(args[pidIndex + 1]));
}
catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
{
    Console.Error.WriteLine(zh
        ? "已找到游戏进程，但 Windows 拒绝读取（错误 5）。请先以管理员身份加载 MiniDrv 内存服务再启动雷达；国际服请确认以管理员身份运行。"
        : "Game process found, but Windows denied read access (error 5). Load the MiniDrv memory service (as Administrator) before starting the radar, or run the international client as Administrator.");
    Console.Error.WriteLine(ex.Message);
    return 3;
}

using var process = attachedProcess;
if (args.Contains("--cn")) GameLayout.IsCn = true;
if (process is null)
{
    Console.Error.WriteLine(zh ? "未找到运行中的 PoE2 游戏进程。" : "PoE2 not running (no matching process found).");
    return 1;
}
Console.WriteLine(zh ? $"已连接 {process.ProcessName}（进程 ID：{process.ProcessId}）" : $"Attached to {process.ProcessName} (PID {process.ProcessId})");
if (process.IsDriverBacked)
    Console.WriteLine(zh ? $"内存读取：MiniDrv（{(GameLayout.IsCn ? "国服布局" : "国际服布局")}）"
        : $"Memory backend: MiniDrv ({(GameLayout.IsCn ? "CN layout" : "international layout")})");

var reader = new MemoryReader(process);

var slot = Bootstrap.ResolveGameStateSlot(process, reader, zh);
if (slot == 0)
    return 2;

Console.WriteLine();
Console.WriteLine(zh ? "雷达已启动。在游戏中打开地图即可查看地形和实体。" : "Radar running. Open the in-game map to see terrain + entities.");
Console.WriteLine(zh ? "异界地图：打开后自动标记节点。将鼠标悬停在地块上并按 F10 查看地图、内容和地貌。" : "Atlas: open it in-game; rings are auto-positioned. F10 over a tile = inspect its map/content/biome.");
Console.WriteLine(zh ? "按 Ctrl+C 退出。" : "Ctrl+C to exit.");

using var app = new RadarApp(process, reader, slot, inputEnabled: !args.Contains("--no-input"), settings: settings);
Console.CancelKeyPress += (_, e) => { e.Cancel = true; app.RequestShutdown(); };
app.Run();

Console.WriteLine(zh ? "已退出。" : "Done.");
return 0;
