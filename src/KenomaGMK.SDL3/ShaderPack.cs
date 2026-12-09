using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace KenomaGMK.SDL3;

/// <summary>KG v1 的两种离线着色器容器。Switch 固定 SPIR-V，Mobile 另外记录 SDL 格式。</summary>
public enum ShaderPackKind { Mobile, Switch }

/// <summary>与 SDL_GPUShaderFormat 对应的现有包载荷。</summary>
public enum PackedShaderFormat : uint { SpirV = 2, Dxbc = 4, Dxil = 8, Msl = 16 }

/// <summary>原编译器写入的参数名、GLSL 类型及字节偏移。</summary>
public sealed record ShaderUniform(string Name, string Type, int Offset);

/// <summary>解码结果。数组归调用方所有，sampler 列表顺序即资源槽顺序。</summary>
public sealed record PackedShader(byte[] Code, string Entry, ShaderUniform[] Uniforms,
    string[] Samplers, string NativeSource, PackedShaderFormat Format);

/// <summary>读取与生成 KMSH、KGSP v1 文件。所有整数采用小端序，字符串沿用 BinaryWriter 的 UTF-8 编码和七位长度前缀。</summary>
public static class ShaderPack
{
    private const int MobileMagic = 0x48534D4B;
    private const int SwitchMagic = 0x5053474B;
    private const int Version = 1;
    private const int MaxSlots = 1024;
    private const int MaxCodeBytes = 16 * 1024 * 1024;

    /// <summary>按原 KG 算法计算区分阶段的 32 位大写十六进制文件名（不含扩展名）。加载仍需比对完整源码。</summary>
    public static string Key(string source, bool vertex)
    {
        ulong a = 14695981039346656037UL, b = 1099511628211UL;
        foreach (byte value in Encoding.UTF8.GetBytes((vertex ? "V\n" : "F\n") + source))
        {
            a = unchecked((a ^ value) * 1099511628211UL);
            b = unchecked((b ^ value) * 14029467366897019727UL);
            b = (b << 13) | (b >> 51);
        }
        return a.ToString("X16") + b.ToString("X16");
    }

    /// <summary>从当前位置读取独立的完整包，核对期望的源码、阶段与后端。流由调用方关闭。</summary>
    /// <exception cref="InvalidDataException">头部、源码、长度、载荷或结尾不符合原包契约。</exception>
    /// <exception cref="EndOfStreamException">元数据在字段中途截断。</exception>
    public static PackedShader Read(Stream input, ShaderPackKind kind, string source, bool vertex, PackedShaderFormat format)
    {
        using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadInt32() != Magic(kind) || reader.ReadInt32() != Version ||
            kind == ShaderPackKind.Mobile && reader.ReadUInt32() != (uint)format ||
            reader.ReadBoolean() != vertex || reader.ReadString() != source)
            throw new InvalidDataException("着色器包的版本、格式、阶段或源码不匹配。");
        string entry = reader.ReadString();
        var uniforms = new ShaderUniform[Count(reader.ReadInt32(), MaxSlots)];
        for (int i = 0; i < uniforms.Length; i++)
            uniforms[i] = new(reader.ReadString(), reader.ReadString(), reader.ReadInt32());
        var samplers = new string[Count(reader.ReadInt32(), MaxSlots)];
        for (int i = 0; i < samplers.Length; i++) samplers[i] = reader.ReadString();
        string nativeSource = reader.ReadString();
        int length = Count(reader.ReadInt32(), MaxCodeBytes);
        byte[] code = reader.ReadBytes(length);
        if (code.Length != length || input.ReadByte() != -1)
            throw new InvalidDataException("着色器包已截断或包含多余字节。");
        ValidatePayload(kind, format, code, nativeSource);
        return new(code, entry, uniforms, samplers, nativeSource, format);
    }

    /// <summary>生成原 KG 可读的包，不更改换行、uniform 偏移、入口名或 sampler 顺序。保留调用方的流。</summary>
    public static void Write(Stream output, ShaderPackKind kind, string source, bool vertex, PackedShader compiled)
    {
        int magic = Magic(kind);
        Count(compiled.Uniforms.Length, MaxSlots);
        Count(compiled.Samplers.Length, MaxSlots);
        Count(compiled.Code.Length, MaxCodeBytes);
        ValidatePayload(kind, compiled.Format, compiled.Code, compiled.NativeSource);
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write(magic);
        writer.Write(Version);
        if (kind == ShaderPackKind.Mobile) writer.Write((uint)compiled.Format);
        writer.Write(vertex);
        writer.Write(source);
        writer.Write(compiled.Entry);
        writer.Write(compiled.Uniforms.Length);
        foreach (var uniform in compiled.Uniforms)
        {
            writer.Write(uniform.Name);
            writer.Write(uniform.Type);
            writer.Write(uniform.Offset);
        }
        writer.Write(compiled.Samplers.Length);
        foreach (var sampler in compiled.Samplers) writer.Write(sampler);
        writer.Write(compiled.NativeSource);
        writer.Write(compiled.Code.Length);
        writer.Write(compiled.Code);
    }

    private static int Magic(ShaderPackKind kind) => kind switch
    {
        ShaderPackKind.Mobile => MobileMagic,
        ShaderPackKind.Switch => SwitchMagic,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static int Count(int count, int max) => count >= 0 && count <= max ? count :
        throw new InvalidDataException("着色器包的元素数或字节数越界。");

    private static void ValidatePayload(ShaderPackKind kind, PackedShaderFormat format, byte[] code, string nativeSource)
    {
        bool valid = format switch
        {
            PackedShaderFormat.SpirV => code.Length >= 20 && code.Length % 4 == 0 &&
                BinaryPrimitives.ReadUInt32LittleEndian(code) == 0x07230203,
            PackedShaderFormat.Msl when kind == ShaderPackKind.Mobile => code.Length > 0 &&
                code[^1] == 0 && Encoding.UTF8.GetString(code, 0, code.Length - 1) == nativeSource,
            _ => false
        };
        if (!valid) throw new InvalidDataException("着色器包的原生载荷不符合指定后端。");
    }
}
