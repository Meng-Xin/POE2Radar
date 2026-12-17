using POE2Radar.Core;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay;

/// <summary>
/// Resolves the PoE2 GameState global-pointer slot via the "Game States" AOB pattern, validated
/// by confirming the full chain resolves to a real local player. Returns the slot address (the
/// thing the RIP-relative instruction points at); deref it each tick to get the live GameState.
/// </summary>
internal static class Bootstrap
{
    public static nint ResolveGameStateSlot(ProcessHandle process, MemoryReader reader, bool zh)
    {
        Console.WriteLine(zh ? "正在定位游戏状态…" : "Scanning for GameState via 'Game States' AOB pattern...");
        var slots = AobScanner.FindGameStateSlots(process, reader);
        foreach (var slot in slots)
        {
            var live = new Poe2Live(reader, slot);
            if (!live.TryResolve(out _, out _, out var localPlayer)) continue;
            Console.WriteLine(zh ? $"  游戏状态：0x{slot:X16}（本地玩家 0x{localPlayer:X16}）" : $"  GameState slot: 0x{slot:X16}  (LocalPlayer 0x{localPlayer:X16})");
            return slot;
        }

        Console.Error.WriteLine(zh ? (slots.Count == 0 ? "未找到游戏状态特征。" : "无法解析当前游戏状态。") : slots.Count == 0
            ? "No GameState signature candidates in this client."
            : "No GameState candidate resolved to an in-game chain.");
        Console.Error.WriteLine(zh ? "请先进入游戏区域，不要停留在登录或角色选择界面。" : "Make sure you're loaded into a zone (not at login / character select).");
        return 0;
    }
}
