// 解码二进制谱面，处理扩展 mod 编号并将数据交给 Chart。

using System.Buffers.Binary;
using System.Text;

namespace KenomaGMK.Core;

/// <summary>
/// VSC1 二进制解码器：小端、字节对齐、单精度源数字。扩展 mod 在读到对象头时注册；截断和非法标记必须带字节位置报错。
/// </summary>
// VSC1：字节对齐的小端 GameMaker buffer；浮点字段一律 f32，读入后再升为 double。
public static class VsbReader
{
    /// <summary>从 VSB 二进制谱面读取音符、元数据及演出数据。</summary>
    /// <param name="path">VSB 文件路径。</param>
    /// <param name="resolveExtraMods">按对象名取其有序扩展表，空项保留原编号。</param>
    /// <param name="maxBytes">允许读取的最大文件长度。</param>
    /// <param name="maxEvents">允许读取的 mod 与回调总数。</param>
    public static Chart Load(string path, Func<string, IReadOnlyList<string>>? resolveExtraMods = null,
        long maxBytes = 128L * 1024 * 1024, int maxEvents = 1_000_000)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > maxBytes) throw new InvalidDataException("VSB exceeds configured size limit.");
        var chart = new Chart { Title = Path.GetFileNameWithoutExtension(path) };
        using var reader = new Input(stream);
        Decode(reader, chart, null, resolveExtraMods, maxEvents);
        chart.BinaryPayloadLength = stream.Position;
        chart.Notes.StableSortByTime();
        return chart;
    }

    /// <summary>按文件顺序读取原始记录和尾随数据，不投影或排序。调用后可重用输入缓冲区。</summary>
    public static VsbDocument ReadRaw(ReadOnlySpan<byte> bytes) => ReadRaw(bytes, "<memory>");

    /// <summary>按文件顺序读取原始记录和尾随数据，记录来源标识，不投影或排序。</summary>
    public static VsbDocument ReadRaw(ReadOnlySpan<byte> bytes, string sourcePath)
    {
        var document = DecodeSnapshot(bytes.ToArray());
        document.SourcePath = sourcePath;
        return document;
    }

    /// <summary>仅同步读取音符段（0xC0..0xC1）并交给轻量 sink，读取到音符段结束即返回，不解码后续 mod 段。</summary>
    public static void ReadNotes(Stream stream, INoteRecordSink sink)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(sink);
        using var reader = new Input(stream);
        Decode(reader, null, null, null, int.MaxValue, sink, stopAfterNotes: true);
    }

    /// <summary>仅从字节缓冲区同步读取音符段（0xC0..0xC1），读取到音符段结束即返回。</summary>
    public static void ReadNotes(byte[] bytes, INoteRecordSink sink)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(sink);
        using var reader = new Input(bytes);
        Decode(reader, null, null, null, int.MaxValue, sink, stopAfterNotes: true);
    }

    /// <summary>直接读取文件并移交缓冲区给原始文档，避免读取后再复制一次。</summary>
    public static VsbDocument LoadRaw(string path)
    {
        var document = DecodeSnapshot(File.ReadAllBytes(path));
        document.SourcePath = Path.GetFullPath(path);
        return document;
    }

    static VsbDocument DecodeSnapshot(byte[] snapshot)
    {
        var document = new VsbDocument(snapshot);
        document.PayloadLength = ReadRecords(snapshot, new VsbDocument.Builder(document));
        return document;
    }

    /// <summary>同步解码到宿主已有的数据结构。仅读取传入数组，不保留其引用；返回包含结束标记的负载字节数。</summary>
    public static int ReadRecords(byte[] bytes, IVsbRecordSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(bytes);
        using var reader = new Input(bytes);
        Decode(reader, null, sink, null, int.MaxValue);
        return (int)reader.Position;
    }

    static void Decode(Input r, Chart? c, IVsbRecordSink? raw,
        Func<string, IReadOnlyList<string>>? resolveExtraMods, int maxEvents,
        INoteRecordSink? noteSink = null, bool stopAfterNotes = false)
    {
        if (!r.ReadBytes(5).SequenceEqual(new byte[]
        {
            86,
            83,
            67,
            1,
            0
        }))
        {
            throw new InvalidDataException("Expected VSC version 1 header (56 53 43 01 00).");
        }
        try
        {
            while (true)
            {
                var flag = r.ReadByte();
                if (flag == 255)
                {
                    break;
                }
                // 0xC0/0xC1 包住音符段，0xE0 是 mod 段，0xFF 结束文件；
                // 未知标记一律带字节位置抛错，不跳过、不假装兼容。
                switch (flag)
                {
                    case 192:
                        while (true)
                        {
                            var f = r.ReadByte();
                            if (f == 193)
                            {
                                break;
                            }
                            if (f != 160)
                            {
                                throw Bad(r, f);
                            }
                            ReadNote(r, c, raw ?? noteSink);
                        }
                        if (stopAfterNotes)
                        {
                            return;
                        }
                        break;
                    case 224:
                        ReadMods(r, c, raw, resolveExtraMods, maxEvents);
                        break;
                    default:
                        throw Bad(r, flag);
                }
            }
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException($"Truncated VSB at byte {r.Position}.", ex);
        }
    }

    static void ReadNote(Input r, Chart? c, INoteRecordSink? raw)
    {
        long offset = r.Position - 1;
        byte type = 0, lane = 0;
        float time = 0;
        Dictionary<int, object>? extra = null;
        while (true)
        {
            var f = r.ReadByte();
            if (f == 161)
            {
                break;
            }
            switch (f)
            {
                case 162:
                    type = r.ReadByte();
                    break;
                case 163:
                    lane = r.ReadByte();
                    break;
                case 164:
                    time = Float(r, c != null);
                    break;
                // 0xA6..0xA7 是扩展字段表：每项先给类型标记再给 ID，值的宽度由类型标记决定。
                case 166:
                    while (true)
                    {
                        var t = r.ReadByte();
                        if (t == 167)
                        {
                            break;
                        }
                        var id = r.ReadByte();
                        var at = r.Position - 2;
                        object value = t switch
                        {
                            176 => r.ReadByte(),
                            177 => r.ReadSByte(),
                            178 => r.ReadUInt32(),
                            179 => r.ReadInt32(),
                            181 => BitConverter.UInt16BitsToHalf(r.ReadUInt16()),
                            182 => Float(r, c != null),
                            183 => r.ReadByte() != 0,
                            184 => CString(r, c != null),
                            _ => throw Bad(r, t)
                        };
                        if (raw != null) raw.AddField((int)at, id, t, value);
                        else (extra ??= new())[id] = value switch
                        {
                            Half h => (double)h,
                            float f32 => (double)f32,
                            _ => value
                        };
                    }
                    break;
                default:
                    throw Bad(r, f);
            }
        }
        if (raw != null)
        {
            raw.EndNote((int)offset, time, type, lane);
            return;
        }
        // 二进制里的时间是毫秒，统一在此除以 1000 转成秒；extra[1] 对 hold 是绝对结束时刻（毫秒），原样保留。
        double end = type == 2 && extra != null && extra.TryGetValue(1, out var e) ? Convert.ToDouble(e) / 1000 : time / 1000d;
        if (!double.IsFinite(end)) throw new InvalidDataException("Non-finite hold end in VSB.");
        if ((type is 0 or 2 or 6 && lane > 3) || (type is 1 or 7 or 8 && lane > 2))
        {
            throw new InvalidDataException($"Invalid lane {lane} for note type {type}.");
        }
        c!.Notes.Add(new Note(time / 1000d, type, lane, end, extra ?? Note.EmptyExtra));
    }

    static void ReadMods(Input r, Chart? c, IVsbRecordSink? raw, Func<string, IReadOnlyList<string>>? resolveExtraMods, int maxEvents)
    {
        long offset = r.Position - 1;
        string name = "obj_base_gimmick";
        byte proxies = 1;
        IReadOnlyList<string> extraMods = [];
        while (true)
        {
            var f = r.ReadByte();
            if (f == 225)
            {
                raw?.EndBlock((int)offset, proxies, name);
                return;
            }
            switch (f)
            {
                case 228:
                    proxies = r.ReadByte();
                    if (c == null) break;
                    c.Proxies = proxies;
                    c.ProxyCountDeclared = true;
                    if (c.Proxies > 64)
                    {
                        throw new InvalidDataException("At most 64 proxies are supported.");
                    }
                    break;
                case 229:
                    // 先读到对象名才能解析扩展 mod 表：表里的位置就是二进制编号，
                    // 因此这张表不排序、不去重、不剔除空项，任何重排都会让后面的 mod ID 整体错位。
                    name = CString(r, c != null);
                    if (c == null) break;
                    c.ObjectName = name;
                    extraMods = resolveExtraMods?.Invoke(c.ObjectName) ?? [];
                    break;
                case 226:
                    while (true)
                    {
                        var at = r.Position;
                        var m = r.ReadByte();
                        if (m == 227)
                        {
                            break;
                        }
                        if (m == 233)
                        {
                            // beat/duration 的单位是拍，秒的换算交给 BPM map；缓动是索引，
                            // 超出 BinaryEases 范围时保留 ease_N 让报告能指出是哪一个，而不是退成 linear。
                            var beat = Float(r, c != null);
                            var duration = Float(r, c != null);
                            var ease = r.ReadByte();
                            var from = Float(r, c != null);
                            // To precedes the ID. Defer validation until the track is known.
                            var to = r.ReadSingle();
                            var id = r.ReadByte();
                            var proxy = r.ReadSByte();
                            // GameMaker 把非正的 duration 当作立即赋值。
                            // Order 用当前计数，保留同一拍事件的二进制先后顺序。
                            if (raw != null) raw.AddMod((int)at, beat, duration, ease, from, to, id, proxy);
                            else c!.Mods.Add(new(beat, duration, Easings.BinaryName(ease),
                                from, ModTarget(to, duration, id, proxy), ModCatalog.Decode(id, c.ObjectName, extraMods), proxy, c.Mods.Count));
                        }
                        else if (m == 236)
                        {
                            // 逐帧函数的区间同样是拍。
                            var begin = Float(r, c != null);
                            var end = Float(r, c != null);
                            var function = CString(r, c != null);
                            if (raw != null) raw.AddCallback((int)at, begin, end, function);
                            else c!.PerFrame.Add(new(begin, end, function));
                        }
                        else
                        {
                            throw Bad(r, m);
                        }
                        if (c != null && (long)c.Mods.Count + c.PerFrame.Count > maxEvents)
                        {
                            throw new InvalidDataException("Too many gimmick events.");
                        }
                    }
                    break;
                default:
                    throw Bad(r, f);
            }
        }
    }

    // cc.Create initializes drawuntil to infinity. nulctrlex resets it with a
    // global immediate write. Keep raw bits in VsbDocument, but keep timeline,
    // JSON and interpolation finite. All representable note times fit in f32.
    internal static float ModTarget(float value, float duration, byte id, sbyte proxy)
    {
        if (float.IsFinite(value)) return value;
        if (float.IsPositiveInfinity(value) && duration == 0 && proxy == -1 &&
            id < ModCatalog.GlobalNames.Count && ModCatalog.GlobalNames[id] == "drawuntil")
            return float.MaxValue;
        throw new InvalidDataException("Non-finite number in VSB.");
    }

    static InvalidDataException Bad(Input r, int value) => new($"Unexpected VSC1 tag 0x{value:X2} at byte {r.Position - 1}.");
    /// <summary>源数字是 f32，读入后才升为 double；NaN/无穷直接拒绝，不让它扩散进时间轴。</summary>
    static float Float(Input r, bool validate)
    {
        var x = r.ReadSingle();
        if (validate && !float.IsFinite(x))
        {
            throw new InvalidDataException("Non-finite number in VSB.");
        }
        return x;
    }

    /// <summary>读 0 结尾的 UTF-8 字符串；64 KiB 内没有终止符就判为截断，避免损坏文件把整个流吃光。</summary>
    static string CString(Input r, bool validate)
    {
        if (!validate) return r.ReadRawString();
        using var b = new MemoryStream();
        for (int i = 0; i < 65536; i++)
        {
            var x = r.ReadByte();
            if (x == 0)
            {
                return Encoding.UTF8.GetString(b.ToArray());
            }
            b.WriteByte(x);
        }
        throw new InvalidDataException("Unterminated VSB string.");
    }

    // Raw 入口已有完整文件快照，直接在数组上读；严格 Chart 入口保留有界文件流的低峰值内存特性。
    sealed class Input : IDisposable
    {
        readonly byte[]? bytes;
        readonly BinaryReader? reader;
        int index;

        internal Input(byte[] bytes) => this.bytes = bytes;
        internal Input(Stream stream) => reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        internal long Position => bytes != null ? index : reader!.BaseStream.Position;

        internal byte ReadByte()
        {
            if (bytes == null) return reader!.ReadByte();
            if ((uint)index >= (uint)bytes.Length) throw new EndOfStreamException();
            return bytes[index++];
        }
        internal sbyte ReadSByte() => unchecked((sbyte)ReadByte());

        ReadOnlySpan<byte> Take(int count)
        {
            if (count > bytes!.Length - index) throw new EndOfStreamException();
            var result = bytes.AsSpan(index, count);
            index += count;
            return result;
        }

        internal byte[] ReadBytes(int count)
        {
            if (bytes == null) return reader!.ReadBytes(count);
            return Take(Math.Min(count, bytes.Length - index)).ToArray();
        }
        internal uint ReadUInt32() => bytes != null ? BinaryPrimitives.ReadUInt32LittleEndian(Take(4)) : reader!.ReadUInt32();
        internal int ReadInt32() => unchecked((int)ReadUInt32());
        internal ushort ReadUInt16() => bytes != null ? BinaryPrimitives.ReadUInt16LittleEndian(Take(2)) : reader!.ReadUInt16();
        internal float ReadSingle() => BitConverter.Int32BitsToSingle(ReadInt32());

        internal string ReadRawString()
        {
            int end = Array.IndexOf(bytes!, (byte)0, index);
            if (end < 0) throw new EndOfStreamException();
            var result = Encoding.UTF8.GetString(bytes!, index, end - index);
            index = end + 1;
            return result;
        }

        public void Dispose() => reader?.Dispose();
    }
}
