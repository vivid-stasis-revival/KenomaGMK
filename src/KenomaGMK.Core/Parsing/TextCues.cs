using System.Globalization;

namespace KenomaGMK.Core;

/// <summary>字幕生效起拍和原始文本。实现可由编辑器或运行时持有。</summary>
public interface ITextCue
{
    /// <summary>开始显示字幕的拍数。</summary>
    double Beat { get; }
    /// <summary>已解码转义符的文本。</summary>
    string Text { get; }
}

/// <summary>原版自定义字幕的按拍查找、属性默认值和文本转义。</summary>
public static class TextCues
{
    static readonly HashSet<string> Kinds = new("textX textY textrot textalp textcolrgb textcolhex textscale textsep textmaxwidth textalignv textalignh".Split(' '));
    /// <summary>将字幕轨道名称拆分为属性与文本 ID。</summary>
    /// <param name="name">完整字幕属性名。</param>
    /// <param name="kind">输出属性种类。</param>
    /// <param name="id">输出字幕 ID。</param>
    /// <returns>成功解析属性名时为 true。</returns>
    public static bool TryMod(string name, out string kind, out string id)
    {
        int i = name.IndexOf('_');
        kind = i < 0 ? name : name[..i];
        id = i < 0 ? "" : name[(i + 1)..];
        return Kinds.Contains(kind);
    }

    /// <summary>未声明轨道时的默认值；legacy 单文件模式的 160/90 是 320×180 逻辑空间的中心，新式多文件模式默认 0。</summary>
    /// <param name="kind">字幕属性键。</param>
    /// <param name="legacy">是否采用旧版无 ID 文本的默认值。</param>
    /// <returns>对应的原版初始值。</returns>
    public static double Default(string kind, bool legacy = false) => kind switch
    {
        "textX" when legacy => 160,
        "textY" when legacy => 90,
        "textalp" or "textscale" or "textsep" or "textalignh" => 1,
        "textcolrgb" or "textcolhex" => 16777215,
        "textmaxwidth" => 20,
        _ => 0
    };

    /// <summary>按源顺序解析字幕行后稳定按拍排序。调用者提供记录工厂以保留宿主公开类型。</summary>
    public static List<T> Parse<T>(string body, string path, Func<double, string, T> create, Action<Diagnostic> report)
        where T : ITextCue
    {
        var cues = new List<T>();
        int line = 0;
        foreach (string raw in body.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw) || raw.TrimStart().StartsWith("//"))
            {
                continue;
            }
            int comma = raw.IndexOf(',');
            if (comma < 0)
            {
                report(new(path, line, "Text row without a comma is ignored, as in the source loader."));
                continue;
            }
            if (!double.TryParse(raw[..comma], NumberStyles.Float, CultureInfo.InvariantCulture, out double beat)
                || !double.IsFinite(beat))
            {
                report(new(path, line, "Expected beat,text; this cue was skipped.", true));
                continue;
            }
            string text = raw[(comma + 1)..].Replace("{{", "{").Replace("}}", "}").Replace("{n}", "\n").Replace("{comma}",
                ",").Replace("{t}", "\t");
            cues.Add(create(beat, text));
        }
        return cues.OrderBy(c => c.Beat).ToList();
    }

    /// <summary>返回最后一个起拍不晚于 beat 的字幕。首条前、空轨及 NaN 查询返回空串。</summary>
    public static string At<T>(IReadOnlyList<T> cues, double beat) where T : ITextCue
    {
        int after = SortedSearch.UpperBound(cues, beat, static cue => cue.Beat);
        return after == 0 ? "" : cues[after - 1].Text;
    }
}
