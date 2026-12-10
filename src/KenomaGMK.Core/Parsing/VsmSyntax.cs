using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KenomaGMK.Core;

/// <summary>解析自保源 VSM 文本行的七字段结构化演出事件，时间与步长单位为拍。</summary>
public readonly record struct VsmClipRow(double Beat, double Duration, string Ease, string From, string To,
    string Name, int Proxy, double? RepeatEnd = null, double RepeatStep = 1, bool ParenthesizedRepeat = false)
{
    /// <summary>最后一次重复触发的拍位置。</summary>
    public double LastBeat => RepeatEnd.HasValue ? Beat + (RepeatCount(unlimited: false) - 1) * RepeatStep : Beat;

    /// <summary>展开出的触发次数；受配置事件总数上限约束。</summary>
    public int RepeatCount(bool unlimited) => RepeatEnd is double end
        ? (int)Math.Min(ResourceLimits.CountLimit(ResourceLimits.MaxEvents, unlimited),
            Math.Floor((end - Beat) / RepeatStep + 1e-7) + 1)
        : 1;
}

/// <summary>VSM 固定词法格式、数字规范化、哨兵值与序列化的公共规则。</summary>
public static partial class VsmSyntax
{
    /// <summary>原版表示沿用当前通道值的哨兵数值。</summary>
    public const double CurrentValueSentinel = 573613;

    [GeneratedRegex(@"^[\p{L}_][\p{L}\p{M}\p{N}_:.\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ModIdentifierRegex();

    /// <summary>从单行 VSM 事件中提取第七字段规范写法之前的第六字段 mod 名，不重解析区间和数值。</summary>
    public static bool TryExtractModName(string lineText, out string modName)
    {
        string[] fields = StripComment(lineText).Trim().Split(',', StringSplitOptions.TrimEntries);
        if (fields.Length == 7 && fields[5].Length > 0)
        {
            modName = fields[5];
            return true;
        }
        modName = "";
        return false;
    }

    /// <summary>去掉行尾 <c>//</c> 注释，仅保留正文语义段。</summary>
    public static string StripComment(string text)
    {
        int comment = text.IndexOf("//", StringComparison.Ordinal);
        return comment < 0 ? text : text[..comment];
    }

    /// <summary>按 VSM 最多四位小数的作者精度格式化有限数值，并将 -0 归零。</summary>
    public static string FormatNumber(double n)
    {
        if (!double.IsFinite(n)) throw new FormatException("A finite number is required.");
        double rounded = Math.Round(n, 4, MidpointRounding.AwayFromZero);
        return rounded == 0 ? "0" : rounded.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>按导出格式收敛数值，去除浮点运算尾巴。</summary>
    public static double CanonicalNumber(double n) =>
        double.Parse(FormatNumber(n), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>按规范化作者数值比较相等性，同时容忍给定浮点误差。</summary>
    public static bool NearlyEqual(double a, double b, double epsilon = 1e-9) =>
        CanonicalNumber(a) == CanonicalNumber(b) || Math.Abs(a - b) <= epsilon;

    /// <summary>将哨兵值 573613 写作 "_"，其余按规范化数字格式化。</summary>
    public static string FormatValue(double n) => n == CurrentValueSentinel ? "_" : FormatNumber(n);

    /// <summary>为界面显示规范化端点文本；无法解析或为 "_" 时保留原文。</summary>
    public static string FormatUiValue(string value)
    {
        if (value == "_") return value;
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n)
            ? FormatNumber(n) : value;
    }

    /// <summary>严格解析 VSM 源文本内的普通或科学记数法浮点数。</summary>
    public static double ParseSourceNumber(string text)
    {
        double n = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(n)) throw new FormatException("Invalid source number.");
        return n;
    }

    /// <summary>解析编辑器输入的数值表达式，支持分数（a/b）与拍加分数（a+b/c）。</summary>
    public static double ParseEditorNumber(string text)
    {
        text = text.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double literal))
        {
            if (!double.IsFinite(literal)) throw new FormatException("A finite number is required.");
            return literal;
        }
        int plus = text.IndexOf('+', 1);
        int slash = text.IndexOf('/');
        double n = plus > 0 ? ParseEditorNumber(text[..plus]) + ParseEditorNumber(text[(plus + 1)..])
            : slash > 0 ? ParseEditorNumber(text[..slash]) / ParseEditorNumber(text[(slash + 1)..])
            : double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(n)) throw new FormatException("A finite number is required.");
        return n;
    }

    /// <summary>检查标识符是否符合 VSM 事件第 6 列命名约束。</summary>
    public static bool IsValidModIdentifier(string name) => !string.IsNullOrEmpty(name) && ModIdentifierRegex().IsMatch(name);

    /// <summary>仅当源行严格符合七字段可编辑语法时返回结构化行，否则返回 null（视为透明保留行）。</summary>
    public static bool TryParseClip(string lineText, out VsmClipRow clip, int maxEvents = ResourceLimits.MaxEvents)
    {
        clip = default;
        string body = StripComment(lineText).Trim();
        if (body.Length == 0 || body[0] is '!' or '#' or ';') return false;
        string[] fields = body.Split(',').Select(static x => x.Trim()).ToArray();
        if (fields.Length != 7) return false;
        try
        {
            var range = VsmBeatRange.Parse(fields[0], ParseSourceNumber, maxEvents);
            double duration = ParseSourceNumber(fields[1]);
            if (fields[3] != "_") ParseSourceNumber(fields[3]);
            if (fields[4] != "_") ParseSourceNumber(fields[4]);
            if (!Easings.IsKnown(fields[2]) || !IsValidModIdentifier(fields[5])) return false;
            int proxy = int.Parse(fields[6], CultureInfo.InvariantCulture);
            if (proxy is < -1 or > 63) return false;
            clip = new(range.Start, duration, fields[2], fields[3], fields[4], fields[5], proxy,
                range.End, range.Step, range.Parenthesized);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>校验可编辑事件各字段的边界与数值合法性。</summary>
    public static void ValidateClip(in VsmClipRow c)
    {
        if (!double.IsFinite(c.Beat) || !double.IsFinite(c.Duration) || Math.Abs(c.Beat) > 1e8 || Math.Abs(c.Duration) > 1e8)
            throw new FormatException("Beat/duration must be finite and within 100 million beats.");
        if (c.Proxy is < -1 or > 63) throw new FormatException("Proxy must be -1 (global) or 0..63.");
        if (!IsValidModIdentifier(c.Name)) throw new FormatException("Invalid mod identifier.");
        if (!Easings.IsKnown(c.Ease)) throw new FormatException("Choose a supported easing.");
        if (c.From != "_") ParseEditorNumber(c.From);
        if (c.To != "_") ParseEditorNumber(c.To);
        if (!double.IsFinite(c.RepeatStep) || c.RepeatStep <= 0 ||
            c.RepeatEnd is double e && (!double.IsFinite(e) || e < c.Beat || (e - c.Beat) / c.RepeatStep > 999_999))
            throw new FormatException("Invalid repeat range (up to one million occurrences).");
    }

    /// <summary>统一收敛拍数、时长与可选端点；normalizeValues 为真时重新规范化 From/To。</summary>
    public static VsmClipRow CanonicalizeClip(in VsmClipRow c, bool normalizeValues) => c with
    {
        Beat = CanonicalNumber(c.Beat),
        Duration = CanonicalNumber(c.Duration),
        RepeatEnd = c.RepeatEnd is double end ? CanonicalNumber(end) : null,
        RepeatStep = CanonicalNumber(c.RepeatStep),
        From = normalizeValues && c.From != "_" ? FormatNumber(ParseEditorNumber(c.From)) : c.From,
        To = normalizeValues && c.To != "_" ? FormatNumber(ParseEditorNumber(c.To)) : c.To
    };

    /// <summary>生成事件行七个逗号分隔字段文本，保留裸冒号或括号重复语法。</summary>
    public static string[] ClipFields(in VsmClipRow c) =>
    [
        c.RepeatEnd is double end
            ? (c.ParenthesizedRepeat
                ? $"{FormatNumber(c.Beat)}(:{FormatNumber(end)}:{FormatNumber(c.RepeatStep)})"
                : $"{FormatNumber(c.Beat)}:{FormatNumber(end)}:{FormatNumber(c.RepeatStep)}")
            : FormatNumber(c.Beat),
        FormatNumber(c.Duration),
        c.Ease,
        c.From,
        c.To,
        c.Name,
        c.Proxy.ToString(CultureInfo.InvariantCulture)
    ];

    /// <summary>将结构化事件序列化为规范的单行 VSM 事件文本。</summary>
    public static string ComposeClip(in VsmClipRow c) => string.Join(',', ClipFields(c));

    /// <summary>只改写变化了的字段值，保留各单元格原有空白与行末注释。</summary>
    public static string RewriteCommaTokens(string lineText, ReadOnlySpan<string> values)
    {
        string body = StripComment(lineText), suffix = lineText[body.Length..];
        string[] parts = body.Split(',');
        if (parts.Length != values.Length) return lineText;
        for (int i = 0; i < parts.Length; i++)
        {
            string token = parts[i];
            int left = token.Length - token.TrimStart().Length, right = token.Length - token.TrimEnd().Length;
            parts[i] = token[..left] + values[i] + (right > 0 ? token[^right..] : "");
        }
        return string.Join(',', parts) + suffix;
    }

    /// <summary>导出规范化的 VSM 事件行：收敛数值并对 underwater / chroma_distort 应用 0.01 下限。</summary>
    public static string NormalizeClipLine(string lineText, in VsmClipRow clip)
    {
        var canonical = CanonicalizeClip(clip, true);
        if (canonical.Name is "fx_underwater" or "fx_chroma_distort")
        {
            static string Safe(string value) => value == "_" ? value : FormatNumber(Math.Max(.01, ParseEditorNumber(value)));
            canonical = canonical with { From = Safe(canonical.From), To = Safe(canonical.To) };
        }
        return RewriteCommaTokens(lineText, ClipFields(canonical));
    }

    /// <summary>规范化 mpf 段的三字段时间边界，无法解析或注释行原样保留。</summary>
    public static string NormalizePerFrameLine(string lineText)
    {
        string body = StripComment(lineText), meaningful = body.Trim();
        if (meaningful.Length == 0 || meaningful[0] is '#' or ';' || meaningful.StartsWith("//", StringComparison.Ordinal))
            return lineText;
        string[] raw = body.Split(',');
        if (raw.Length != 3) return lineText;
        try
        {
            string[] values = [FormatNumber(ParseSourceNumber(raw[0].Trim())), FormatNumber(ParseSourceNumber(raw[1].Trim())), raw[2].Trim()];
            return RewriteCommaTokens(lineText, values);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return lineText;
        }
    }

    /// <summary>从已解析的 <see cref="Chart"/> 反向生成遵循原版语义的 canonical VSM 文本。</summary>
    public static string SerializeChart(Chart chart)
    {
        var text = new StringBuilder($"!obj:{chart.ObjectName}\n");
        if (chart.ProxyCountDeclared || chart.Mods.Any(m => m.Proxy >= 0))
            text.AppendLine($"!proxies:{chart.Proxies}");
        foreach (var pair in chart.Metadata.Where(static x => x.Key is not ("obj" or "proxies")))
            text.AppendLine($"!{pair.Key}:{pair.Value}");
        foreach (var m in chart.Mods.OrderBy(static m => m.Order))
            text.AppendLine($"{FormatNumber(m.Beat)},{FormatNumber(m.Duration)},{m.Ease},{FormatValue(m.From)},{FormatValue(m.To)},{m.Name},{m.Proxy.ToString(CultureInfo.InvariantCulture)}");
        if (chart.PerFrame.Count > 0)
        {
            text.AppendLine("mpf");
            foreach (var m in chart.PerFrame)
                text.AppendLine($"{FormatNumber(m.StartBeat)},{FormatNumber(m.EndBeat)},{m.Function}");
        }
        return text.ToString();
    }
}
