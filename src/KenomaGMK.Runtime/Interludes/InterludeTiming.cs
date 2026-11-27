using System.Text.RegularExpressions;

namespace KenomaGMK.Runtime.Interludes;

/// <summary>剧情显示时钟独立于歌曲时钟。显式阅读时长与实时确认都使用去除控制标签后的 UTF-16 长度。</summary>
public static partial class InterludeTiming
{
    [GeneratedRegex("`[a-z]+\\{[^}]*\\}", RegexOptions.CultureInvariant)]
    private static partial Regex Markup();

    /// <summary>统计打字机实际显示的 UTF-16 单元数。</summary>
    public static int VisibleLength(string text)
    {
        int count = text.Length;
        foreach (var match in Markup().EnumerateMatches(text)) count -= match.Length;
        return count;
    }

    /// <summary>离线预览通过宿主提供的阅读速度估算持续秒数。有显式时长时优先使用该值。</summary>
    public static double PreviewDuration(double? duration, string? text, double actionDuration,
        double minimumSeconds, double charactersPerSecond, double paddingSeconds) => duration ??
        (text == null ? actionDuration : Math.Max(minimumSeconds, VisibleLength(text) / charactersPerSecond + paddingSeconds));

    /// <summary>实时呈现按每毫秒 0.1 个字符揭示；已按键全部揭示时立即允许下一次确认。</summary>
    public static bool FullyRevealed(string text, double elapsedMs, bool revealAll) =>
        revealAll || elapsedMs * .1 >= VisibleLength(text);
}
