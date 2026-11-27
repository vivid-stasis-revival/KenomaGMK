using System.Security.Cryptography;

namespace KenomaGMK.Core;

/// <summary>VSB 的有类型原始字段。Offset 指向类型标记；同键字段按源顺序全部保留。</summary>
public sealed record VsbField(int Offset, byte Key, byte Type, object Value);

/// <summary>原始音符。时间以文件内单精度毫秒表示，Index 为读取顺序。</summary>
public sealed record VsbNote(int Index, int Offset, float TimeMs, byte Type, byte Lane, IReadOnlyList<VsbField> Extras)
{
    /// <summary>按原版覆盖规则查找最后一个匹配字段。</summary>
    public VsbField? LastField(byte key)
    {
        for (int i = Extras.Count - 1; i >= 0; i--)
            if (Extras[i].Key == key) return Extras[i];
        return null;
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
    /// <summary>包含结束标记与尾随签名的完整文件。</summary>
    public ReadOnlyMemory<byte> Bytes { get; }
    /// <summary>完整文件的 SHA-256 小写十六进制摘要。</summary>
    public string Sha256 { get; }
    /// <summary>从首字节至 FF 结束标记的字节数，含标记。</summary>
    public int PayloadLength { get; internal set; }
    /// <summary>FF 后附加的数据，可为空。</summary>
    public ReadOnlyMemory<byte> TrailingData => Bytes[PayloadLength..];
    /// <summary>全部音符和时间控制记录，按文件顺序。</summary>
    public IReadOnlyList<VsbNote> Notes { get; }
    /// <summary>全部对象块，按文件顺序。</summary>
    public IReadOnlyList<VsbBlock> Blocks { get; }
    /// <summary>原版游玩选择最后声明的对象块。</summary>
    public VsbBlock? ActiveBlock => Blocks.Count == 0 ? null : Blocks[^1];
}
