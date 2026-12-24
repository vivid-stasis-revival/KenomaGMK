// 读取文本谱面，以秒存储音符时刻并记录源方言和行诊断。

using System.Globalization;
using System.Text;

namespace KenomaGMK.Core;

/// <summary>
/// 文本音符解析器。逐行报告格式错误，保留可用音符；原文件单位转换集中在解析边界，输出统一为秒。
/// </summary>
// 自制曲加载器使用的文本谱面格式。时间与 hold 结束时刻都是毫秒，在此边界一次性转成秒。
public static class VscReader
{
    /// <summary>从 VSC 文本谱面解析数据行并记录其格式方言。</summary>
    /// <param name="path">VSC 文本文件路径。</param>
    /// <param name="maxBytes">解析前检查的文件字节上限。</param>
    /// <returns>含有效音符与行诊断的谱面。</returns>
    public static Chart Load(string path, long maxBytes = 128L * 1024 * 1024)
    {
        if (new FileInfo(path).Length > maxBytes)
        {
            throw new InvalidDataException("VSC exceeds the configured size limit.");
        }
        var chart = new Chart
        {
            Title = Path.GetFileNameWithoutExtension(path)
        };
        foreach (var (line, parts) in DataRows(File.ReadLines(path)))
        {
            try
            {
                // CSM 3.4.0 才定义第五列 modExtra。只按源文本实际出现的第五列识别格式；
                // 没出现就保持 Legacy，绝不因为 K/G 自己支持 3.4 而替旧谱“升级”格式。
                if (parts.Length >= 5) chart.VscDialect = VscDialect.Csm340;
                if (parts.Length < 3)
                {
                    throw new FormatException("Expected time_ms,type,lane[,extra[,modExtra]].");
                }
                // 第一列是毫秒，除以 1000 后 Note 内部统一是秒。
                double time = Number(parts[0]) / 1000;
                int type = int.Parse(parts[1], CultureInfo.InvariantCulture), lane = int.Parse(parts[2], CultureInfo.InvariantCulture);
                if (type is < 0 or > 8)
                {
                    throw new FormatException("Unknown note type: " + type);
                }
                if ((type is 0 or 2 or 6) && (lane < 0 || lane > 3) || (type is 1 or 7 or 8) && (lane < 0 || lane > 2))
                {
                    throw new FormatException("Invalid note lane.");
                }
                Dictionary<int, object>? extra = null;
                Dictionary<string, string?>? modExtra = null;
                if (parts.Length >= 5 && parts[4].Length > 0)
                {
                    modExtra = ParseModExtra(parts[4]);
                }
                double end = time;
                if (type == 2)
                {
                    if (parts.Length < 4)
                    {
                        throw new FormatException("Hold requires absolute end time in milliseconds.");
                    }
                    end = Number(parts[3]) / 1000;
                    // 6222 的负长条用较早的绝对尾锚绘制，仍在第一列指定的时刻按下。
                    // 回写毫秒：extra[1] 沿用 VSB 的槽位含义，hold 存绝对结束毫秒，报告和导出共用同一表示。
                    (extra ??= new())[1] = end * 1000;
                }
                else if (type == 3)
                {
                    if (parts.Length < 4)
                    {
                        throw new FormatException("Timing row requires b:BPM metadata.");
                    }
                    foreach (var field in parts[3].Split('|'))
                    {
                        int colon = field.IndexOf(':');
                        if (colon < 0)
                        {
                            continue;
                        }
                        var key = field[..colon];
                        var data = field[(colon + 1)..];
                        if (data == "undefined" || data.Length == 0)
                        {
                            continue;
                        }
                        double n = Number(data);
                        if (key == "b")
                        {
                            if (n <= 0 || n > 10000)
                            {
                                throw new FormatException("Invalid BPM.");
                            }
                            // 变速行复用 extra[1] 存 BPM（hold 行存的是结束毫秒），由音符 type 区分。
                            (extra ??= new())[1] = n;
                        }
                        // 时间戳列始终是权威值；t 只是编辑器的对齐锚点，不参与换算。
                        else if (key is "v" or "s")
                        {
                            chart.Diagnostics.Add(new(path, line, $"VSC timing '{key}' is not applied."));
                        }
                    }
                }
                chart.Notes.Add(new(time, type, lane, end, extra ?? Note.EmptyExtra, modExtra));
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                chart.Diagnostics.Add(new(path, line, ex.Message, true));
            }
        }
        // 按时间升序，后续查询才能二分；解析失败的行只留诊断，不影响其余音符。
        // 同上：排序稳定，同一时刻的音符保留源文件里的先后。
        chart.Notes.StableSortByTime();
        return chart;
    }

    /// <summary>
    /// 按游玩协议读取 UTF-8 VSC。时间与 extra 直接解析为 float32 毫秒，
    /// 原始声明按文件顺序同步交给 sink，不执行排序、轨道校验或回调。
    /// 少于三列的行跳过；类型或数值无效时保留 FormatException / OverflowException。
    /// </summary>
    public static void ReadRecords(ReadOnlySpan<byte> bytes, INoteRecordSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        string text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        foreach (var (_, fields) in DataRows(LineFeedRows(text)))
        {
            if (fields.Length < 3) continue;
            float timeMs = float.Parse(fields[0], CultureInfo.InvariantCulture);
            byte type = byte.Parse(fields[1]);
            byte lane = byte.Parse(fields[2]);
            if (fields.Length > 3 && type is 2 or 3)
            {
                string value = fields[3];
                if (type == 3)
                {
                    // 原始游玩读取器取第一组元数据的最后一个冒号后缀，包括无键形式。
                    // 严格 Chart 另按 b: 键识别 BPM，两种读取契约的异常边界不同。
                    int pipe = value.IndexOf('|');
                    if (pipe >= 0) value = value[..pipe];
                    value = value[(value.LastIndexOf(':') + 1)..];
                }
                sink.AddField(0, 1, 0xb6, float.Parse(value, CultureInfo.InvariantCulture));
            }
            sink.EndNote(0, timeMs, type, lane);
        }
    }

    /// <summary>
    /// 按游玩协议载入 UTF-8 VSC 文本谱面并关联同曲难度或 GLOBAL 的 VSM，
    /// 输出与 VSB 统一的 <see cref="VsbDocument"/> 并附带解析后的 <see cref="VsbDocument.SourceChart"/>。
    /// </summary>
    public static VsbDocument LoadDocument(string path, Func<string, IReadOnlyList<string>>? resolveExtraMods = null,
        long maxChartBytes = ResourceLimits.ChartBytes, long maxVsmBytes = ResourceLimits.VsmBytes,
        int maxEvents = ResourceLimits.MaxEvents)
    {
        if (ResourceLimits.Exceeds(new FileInfo(path).Length, maxChartBytes))
        {
            throw new InvalidDataException("VSC exceeds the configured size limit.");
        }
        byte[] bytes = File.ReadAllBytes(path);
        var collector = new RawNoteCollector();
        ReadRecords(bytes, collector);
        List<VsbNote> ordered = collector.Notes.OrderBy(static n => n.TimeMs).ToList();

        Chart? sourceChart = null;
        List<VsbBlock> blocks = [];
        string? gimmickPath = SongResources.FromFile(path).Gimmick;
        if (gimmickPath != null)
        {
            long effectiveVsmLimit = ResourceLimits.Unlimited ? long.MaxValue : maxVsmBytes;
            int effectiveEventLimit = ResourceLimits.CountLimit(maxEvents);
            sourceChart = new Chart
            {
                Title = Path.GetFileNameWithoutExtension(path)
            };
            VsmReader.ReplaceMods(sourceChart, gimmickPath, effectiveVsmLimit, effectiveEventLimit);
            foreach (var m in sourceChart.Mods)
            {
                if (m.Ease.Length > 0 && !Easings.IsKnown(m.Ease))
                {
                    throw new InvalidDataException($"Unsupported VSM easing: {m.Ease}.");
                }
            }
            byte proxyCount = (byte)(sourceChart.ProxyCountDeclared ? sourceChart.Proxies : 0);
            if (sourceChart.ObjectName == "obj_custom_gimmick")
            {
                blocks.Add(new(0, proxyCount, sourceChart.ObjectName, [], []));
            }
            else
            {
                IReadOnlyList<string> extraMods = resolveExtraMods?.Invoke(sourceChart.ObjectName) ?? [];
                var mods = new List<VsbMod>(sourceChart.Mods.Count);
                foreach (var m in sourceChart.Mods)
                {
                    if (m.Proxy >= sbyte.MinValue && m.Proxy <= sbyte.MaxValue
                        && ModCatalog.TryEncode(m.Name, extraMods) is byte id
                        && Easings.TryBinaryId(m.Ease) is byte ease)
                    {
                        mods.Add(new(mods.Count, 0, (float)m.Beat, (float)m.Duration, ease,
                            (float)m.From, (float)m.To, id, (sbyte)m.Proxy));
                    }
                }
                var callbacks = new List<VsbCallback>(sourceChart.PerFrame.Count);
                foreach (var cb in sourceChart.PerFrame)
                {
                    callbacks.Add(new(callbacks.Count, 0, (float)cb.StartBeat, (float)cb.EndBeat, cb.Function));
                }
                blocks.Add(new(0, proxyCount, sourceChart.ObjectName, mods.AsReadOnly(), callbacks.AsReadOnly()));
            }
        }
        return VsbDocument.Create(path, bytes, bytes.Length, ordered, blocks, sourceChart);
    }

    sealed class RawNoteCollector : INoteRecordSink
    {
        List<VsbField>? fields;
        internal List<VsbNote> Notes { get; } = [];

        public void AddField(int offset, byte key, byte type, object value) =>
            (fields ??= []).Add(new(offset, key, type, value));

        public void EndNote(int offset, float timeMs, byte type, byte lane)
        {
            IReadOnlyList<VsbField> extras = fields == null ? Array.Empty<VsbField>() : fields.AsReadOnly();
            Notes.Add(new(Notes.Count, offset, timeMs, type, lane, extras));
            fields = null;
        }
    }

    // 游玩文件按 LF 分行；单独的 CR 位于行内时仍按旧读法处理。
    static IEnumerable<string> LineFeedRows(string text)
    {
        int start = 0;
        while (start < text.Length)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0) end = text.Length;
            yield return text[start..end];
            start = end + 1;
        }
    }

    static IEnumerable<(int Line, string[] Fields)> DataRows(IEnumerable<string> lines)
    {
        int number = 0;
        foreach (string line in lines)
        {
            number++;
            string value = line.Trim();
            if (value.Length == 0 || value.StartsWith("//", StringComparison.Ordinal) || value.StartsWith('#')) continue;
            yield return (number, value.Split(',', 5));
        }
    }

    /// <summary>
    /// CSM 3.4.0 的第五列：key:value|key2:value2。与原脚本一致，只取冒号后的第一段；
    /// undefined 保留为 null，未知键和值原样保存，K/G 不替第三方 mod 猜语义。
    /// </summary>
    static Dictionary<string, string?> ParseModExtra(string text)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (string field in text.Split('|'))
        {
            var parts = field.Split(':');
            if (parts.Length < 2) continue;
            string key = parts[0].Trim();
            if (key.Length == 0) continue;
            string raw = parts[1];
            result[key] = raw == "undefined" ? null : raw.Trim();
        }
        return result;
    }

    static double Number(string text)
    {
        double n = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(n))
        {
            throw new FormatException("Non-finite value.");
        }
        return n;
    }
}

