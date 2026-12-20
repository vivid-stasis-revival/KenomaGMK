using System.Globalization;
using System.Security.Cryptography;

namespace KenomaGMK.Core;

/// <summary>VSB 的有类型原始字段。Offset 指向类型标记；同键字段按源顺序全部保留。</summary>
public sealed record VsbField(int Offset, byte Key, byte Type, object Value)
{
    /// <summary>将数字、Half 或字符串字段值按 InvariantCulture 转为双精度浮点。</summary>
    public double AsNumber() => Value switch
    {
        Half half => (double)half,
        string text => double.Parse(text, CultureInfo.InvariantCulture),
        _ => Convert.ToDouble(Value, CultureInfo.InvariantCulture)
    };
}

/// <summary>原始音符。时间以文件内单精度毫秒表示，Index 为读取顺序。</summary>
public sealed record VsbNote(int Index, int Offset, float TimeMs, byte Type, byte Lane, IReadOnlyList<VsbField> Extras)
{
    /// <summary>单精度时间字段的 IEEE 754 位模式。</summary>
    public int TimeBits => BitConverter.SingleToInt32Bits(TimeMs);

    /// <summary>按原版覆盖规则查找最后一个匹配字段。</summary>
    public VsbField? LastField(byte key)
    {
        for (int i = Extras.Count - 1; i >= 0; i--)
            if (Extras[i].Key == key) return Extras[i];
        return null;
    }

    /// <summary>按原版覆盖规则尝试获取最后一个匹配字段。</summary>
    public bool TryGetExtra(byte key, out VsbField value)
    {
        value = LastField(key)!;
        return value != null;
    }
}

/// <summary>原始轨道记录。拍、持续拍数与端点值保留单精度位模式。</summary>
public sealed record VsbMod(int Index, int Offset, float StartBeat, float DurationBeats, byte EaseId,
    float From, float To, byte ModId, sbyte Proxy);

/// <summary>二进制逐帧回调声明，起止位置以拍为单位。</summary>
public sealed record VsbCallback(int Index, int Offset, float BeginBeat, float EndBeat, string Name);

/// <summary>一个 E0 块及其源序事件。缺省 proxy 数为 1。</summary>
public sealed record VsbBlock(int Offset, byte ProxyCount, string ObjectName, IReadOnlyList<VsbMod> Mods,
    IReadOnlyList<VsbCallback> Callbacks);

/// <summary>拥有输入字节快照及文件顺序视图。Raw 读取不执行业务校验或回调。</summary>
public sealed class VsbDocument
{
    internal VsbDocument(byte[] bytes)
    {
        Bytes = bytes;
        Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        Notes = SourceNotes.AsReadOnly();
        Blocks = SourceBlocks.AsReadOnly();
    }
    internal List<VsbNote> SourceNotes { get; } = [];
    internal List<VsbBlock> SourceBlocks { get; } = [];
    // 每次读取使用一个独立构造器；异常时尚未完成的块不会发布给调用方。
    internal sealed class Builder(VsbDocument document) : IVsbRecordSink
    {
        List<VsbField>? fields;
        List<VsbMod> mods = [];
        List<VsbCallback> callbacks = [];
        int modIndex, callbackIndex;

        public void AddField(int offset, byte key, byte type, object value) =>
            (fields ??= []).Add(new(offset, key, type, value));

        public void EndNote(int offset, float timeMs, byte type, byte lane)
        {
            IReadOnlyList<VsbField> extras = fields == null ? Array.Empty<VsbField>() : fields.AsReadOnly();
            document.SourceNotes.Add(new(document.SourceNotes.Count, offset, timeMs, type, lane, extras));
            fields = null;
        }

        public void AddMod(int offset, float beat, float duration, byte ease, float from, float to, byte id, sbyte proxy) =>
            mods.Add(new(modIndex++, offset, beat, duration, ease, from, to, id, proxy));
        public void AddCallback(int offset, float begin, float end, string name) =>
            callbacks.Add(new(callbackIndex++, offset, begin, end, name));

        public void EndBlock(int offset, byte proxies, string name)
        {
            document.SourceBlocks.Add(new(offset, proxies, name, mods.AsReadOnly(), callbacks.AsReadOnly()));
            mods = [];
            callbacks = [];
        }
    }
    /// <summary>来源文件路径或内存标识。</summary>
    public string SourcePath { get; internal set; } = "<memory>";
    /// <summary>包含结束标记与尾随签名的完整文件。</summary>
    public ReadOnlyMemory<byte> Bytes { get; }
    /// <summary>完整文件的 SHA-256 小写十六进制摘要。</summary>
    public string Sha256 { get; }
    /// <summary>从首字节至 FF 结束标记的字节数，含标记。</summary>
    public int PayloadLength { get; internal set; }
    /// <summary>FF 后附加的数据，可为空。</summary>
    public ReadOnlyMemory<byte> TrailingData => Bytes[PayloadLength..];
    /// <summary>FF 结束标记之后的尾随字节数。</summary>
    public int TrailingLength => Bytes.Length - PayloadLength;
    /// <summary>全部音符和时间控制记录，按文件顺序。</summary>
    public IReadOnlyList<VsbNote> Notes { get; }
    /// <summary>全部对象块，按文件顺序。</summary>
    public IReadOnlyList<VsbBlock> Blocks { get; }
    IReadOnlyList<VsbMod>? mods;
    IReadOnlyList<VsbCallback>? callbacks;
    /// <summary>所有对象块展平后的源序 mod 列表。</summary>
    public IReadOnlyList<VsbMod> Mods => mods ??= SourceBlocks.SelectMany(b => b.Mods).ToArray();
    /// <summary>所有对象块展平后的源序回调列表。</summary>
    public IReadOnlyList<VsbCallback> Callbacks => callbacks ??= SourceBlocks.SelectMany(b => b.Callbacks).ToArray();
    /// <summary>原版游玩选择最后声明的对象块。</summary>
    public VsbBlock? ActiveBlock => Blocks.Count == 0 ? null : Blocks[^1];
    /// <summary>活动对象块声明的对象名，缺省为空字符串。</summary>
    public string GimmickObject => ActiveBlock?.ObjectName ?? "";
    /// <summary>活动对象块声明的 Proxy 数量，无对象块时为 0。</summary>
    public int ProxyCount => ActiveBlock?.ProxyCount ?? 0;
    /// <summary>文本谱面文档伴随解析出的源 <see cref="Chart"/>（VSC/VSM）；纯二进制文档为 null。</summary>
    public Chart? SourceChart { get; internal set; }

    internal static VsbDocument Create(string sourcePath, byte[] bytes, int payloadLength,
        IEnumerable<VsbNote> notes, IEnumerable<VsbBlock> blocks, Chart? sourceChart = null)
    {
        var doc = new VsbDocument(bytes)
        {
            SourcePath = sourcePath,
            PayloadLength = payloadLength,
            SourceChart = sourceChart
        };
        doc.SourceNotes.AddRange(notes);
        doc.SourceBlocks.AddRange(blocks);
        return doc;
    }

    /// <summary>将无损 VSB 文档投影为运行用 <see cref="Chart"/>，执行与严格读取一致的数值/轨道校验与扩展表映射。</summary>
    public Chart ToChart(Func<string, IReadOnlyList<string>>? resolveExtraMods = null, int maxEvents = 1_000_000, bool allowReversedHolds = true)
    {
        var chart = new Chart
        {
            Title = SourcePath is "<memory>" ? "UNTITLED" : Path.GetFileNameWithoutExtension(SourcePath),
            BinaryPayloadLength = PayloadLength
        };
        foreach (var note in Notes)
        {
            if (!float.IsFinite(note.TimeMs)) throw new InvalidDataException("Non-finite number in VSB.");
            Dictionary<int, object>? extra = null;
            if (note.Extras.Count > 0)
            {
                extra = new Dictionary<int, object>(note.Extras.Count);
                foreach (var field in note.Extras)
                {
                    if (field.Value is float f32 && !float.IsFinite(f32)) throw new InvalidDataException("Non-finite number in VSB.");
                    if (field.Value is string s && s.Length > 65536) throw new InvalidDataException("Unterminated VSB string.");
                    extra[field.Key] = field.Value switch
                    {
                        Half h => (double)h,
                        float single => (double)single,
                        _ => field.Value
                    };
                }
            }
            double start = note.TimeMs / 1000d;
            double end = note.Type == 2 && extra != null && extra.TryGetValue(1, out var e) ? Convert.ToDouble(e) / 1000d : start;
            if (!double.IsFinite(end)) throw new InvalidDataException("Non-finite hold end in VSB.");
            if (!allowReversedHolds && note.Type == 2 && end < start) throw new InvalidDataException("Hold ends before its start.");
            if ((note.Type is 0 or 2 or 6 && note.Lane > 3) || (note.Type is 1 or 7 or 8 && note.Lane > 2))
                throw new InvalidDataException($"Invalid lane {note.Lane} for note type {note.Type}.");
            chart.Notes.Add(new Note(start, note.Type, note.Lane, end, extra ?? Note.EmptyExtra));
        }
        foreach (var block in Blocks)
        {
            if (block.ProxyCount > 64) throw new InvalidDataException("At most 64 proxies are supported.");
            chart.Proxies = block.ProxyCount;
            chart.ProxyCountDeclared = true;
            chart.ObjectName = block.ObjectName;
            IReadOnlyList<string> extraMods = resolveExtraMods?.Invoke(block.ObjectName) ?? [];
            foreach (var mod in block.Mods)
            {
                if (!float.IsFinite(mod.StartBeat) || !float.IsFinite(mod.DurationBeats) || !float.IsFinite(mod.From))
                    throw new InvalidDataException("Non-finite number in VSB.");
                if ((long)chart.Mods.Count + chart.PerFrame.Count >= maxEvents)
                    throw new InvalidDataException("Too many gimmick events.");
                chart.Mods.Add(new(mod.StartBeat, mod.DurationBeats, Easings.BinaryName(mod.EaseId),
                    mod.From, VsbReader.ModTarget(mod.To, mod.DurationBeats, mod.ModId, mod.Proxy),
                    ModCatalog.Decode(mod.ModId, block.ObjectName, extraMods), mod.Proxy, chart.Mods.Count));
            }
            foreach (var cb in block.Callbacks)
            {
                if (!float.IsFinite(cb.BeginBeat) || !float.IsFinite(cb.EndBeat))
                    throw new InvalidDataException("Non-finite number in VSB.");
                if ((long)chart.Mods.Count + chart.PerFrame.Count >= maxEvents)
                    throw new InvalidDataException("Too many gimmick events.");
                chart.PerFrame.Add(new(cb.BeginBeat, cb.EndBeat, cb.Name));
            }
        }
        chart.Notes.StableSortByTime();
        return chart;
    }
}
