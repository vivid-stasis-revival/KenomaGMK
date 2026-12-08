using System.Text;

namespace KenomaGMK.Core;

/// <summary>识别并保留文本源文件的 BOM 前导字节与严格字符编码，供写回时逐字节还原。</summary>
public static class SourceEncoding
{
    /// <summary>严格编码（默认 UTF-8 无 BOM，遇到非法字节直接报错）与原始 BOM 前导字节。</summary>
    public readonly record struct Spec(Encoding Encoding, byte[] Preamble);

    /// <summary>创建一个默认的不带 BOM 的严格 UTF-8 编码配置。</summary>
    public static Spec DefaultStrictUtf8() => new(new UTF8Encoding(false, true), []);

    /// <summary>检查文件前缀以识别 UTF-32、UTF-16 或 UTF-8 BOM；无 BOM 时使用严格 UTF-8。</summary>
    public static Spec Detect(ReadOnlySpan<byte> prefix)
    {
        // UTF-32 LE 前两字节与 UTF-16 LE 相同，必须优先判断四字节 BOM。
        if (prefix.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            return new(new UTF8Encoding(false, true), [0xEF, 0xBB, 0xBF]);
        if (prefix.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 }))
            return new(new UTF32Encoding(false, false, true), [0xFF, 0xFE, 0, 0]);
        if (prefix.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF }))
            return new(new UTF32Encoding(true, false, true), [0, 0, 0xFE, 0xFF]);
        if (prefix.StartsWith(new byte[] { 0xFF, 0xFE }))
            return new(new UnicodeEncoding(false, false, true), [0xFF, 0xFE]);
        if (prefix.StartsWith(new byte[] { 0xFE, 0xFF }))
            return new(new UnicodeEncoding(true, false, true), [0xFE, 0xFF]);
        return DefaultStrictUtf8();
    }

    /// <summary>按流起始字节检测 BOM 并定位正文起点，返回匹配的编码规则及文本读取器。</summary>
    public static (Spec Spec, StreamReader Reader) OpenReader(Stream stream, int bufferSize = 64 * 1024)
    {
        Span<byte> prefix = stackalloc byte[4];
        int read = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        var spec = Detect(prefix[..read]);
        stream.Position = spec.Preamble.Length;
        var reader = new StreamReader(stream, spec.Encoding, detectEncodingFromByteOrderMarks: false, bufferSize: bufferSize, leaveOpen: true);
        return (spec, reader);
    }

    /// <summary>按大小上限读取保留 BOM 与编码的完整文本。</summary>
    public static (Spec Spec, string Text) ReadAllText(string path, long maxBytes, bool unlimited = false)
    {
        if (ResourceLimits.Exceeds(new FileInfo(path).Length, maxBytes, unlimited))
            throw new InvalidDataException($"Text file exceeds limit ({maxBytes} bytes): {path}");
        using var stream = File.OpenRead(path);
        if (ResourceLimits.Exceeds(stream.Length, maxBytes, unlimited))
            throw new InvalidDataException($"Text file exceeds limit ({maxBytes} bytes): {path}");
        var (spec, reader) = OpenReader(stream);
        using (reader) return (spec, reader.ReadToEnd());
    }

    /// <summary>将文本按指定严格编码写出，并在开头拼回原始 BOM 前导字节。</summary>
    public static byte[] EncodeWithPreamble(Spec spec, string text)
    {
        byte[] body = spec.Encoding.GetBytes(text);
        byte[] result = new byte[spec.Preamble.Length + body.Length];
        spec.Preamble.CopyTo(result, 0);
        body.CopyTo(result, spec.Preamble.Length);
        return result;
    }
}
