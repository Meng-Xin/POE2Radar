using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay;

/// <summary>Display-only translations. Game IDs, rule values and API payloads stay in their original language.</summary>
internal static class UiText
{
    private static readonly Dictionary<string, string> Game = LoadGame();

    internal static string GameLabel(string text) => Game.GetValueOrDefault(text.Trim(), text);

    internal static string DashboardJson()
    {
        var labels = Read("Dashboard");
        foreach (var pair in Game) labels.TryAdd(pair.Key, pair.Value);
        // Default JSON escaping also protects the surrounding inline script.
        return JsonSerializer.Serialize(new { labels, notes = Read("Notes") });
    }

    // Use Windows character mapping directly: StrConv can reject zh-CN on ICU-based .NET.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int length,
        StringBuilder result, int capacity, nint version, nint reserved, nint sortHandle);

    private static Dictionary<string, string> LoadGame()
    {
        var labels = Read("Game");
        foreach (var (source, traditional) in AtlasMapData.Shared.TraditionalChinese)
        {
            if (string.IsNullOrWhiteSpace(traditional) || labels.ContainsKey(source)) continue;
            const uint SimplifiedChinese = 0x02000000;
            var buffer = new StringBuilder(traditional.Length + 1);
            var count = LCMapStringEx("zh-CN", SimplifiedChinese, traditional, -1, buffer, buffer.Capacity, 0, 0, 0);
            labels[source] = (count > 0 ? buffer.ToString() : traditional).Replace("头目", "首领");
        }
        return labels;
    }

    private static Dictionary<string, string> Read(string name)
    {
        using var stream = typeof(UiText).Assembly.GetManifestResourceStream($"POE2Radar.Overlay.Localization.{name}.json");
        return stream == null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
    }
}
