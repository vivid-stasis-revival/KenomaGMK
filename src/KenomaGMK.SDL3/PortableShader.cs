using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;

namespace KenomaGMK.SDL3;

/// <summary>KSP1 只保存 SPIR-V 和宿主写入 uniform、绑定 sampler 所需的元数据。</summary>
public sealed record PortableShader(bool Vertex, string SourceHash, ShaderUniform[] Uniforms, string[] Samplers, byte[] SpirV)
{
    /// <summary>生成带完整源码摘要的统一包。输入必须已离线编译。</summary>
    public static void Write(Stream destination, string source, bool vertex, PackedShader shader)
    {
        if (shader.Format != PackedShaderFormat.SpirV || shader.Entry != "main")
            throw new InvalidDataException("KSP1 要求 SPIR-V 的 main 入口。");
        using var w = new BinaryWriter(destination,Encoding.UTF8,true);
        w.Write("KSP1"u8);
        w.Write(vertex);
        w.Write(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        w.Write(shader.Uniforms.Length);
        foreach (var u in shader.Uniforms) { w.Write(u.Name); w.Write(u.Type); w.Write(u.Offset); }
        w.Write(shader.Samplers.Length);
        foreach (string name in shader.Samplers) w.Write(name);
        w.Write(shader.Code.Length);
        w.Write(shader.Code);
    }

    /// <summary>校验格式和字段界限后读取包。调用方关闭输入流。</summary>
    public static PortableShader Read(Stream source)
    {
        using var r = new BinaryReader(source,Encoding.UTF8,true);
        if (!r.ReadBytes(4).AsSpan().SequenceEqual("KSP1"u8)) throw new InvalidDataException("未知的 shader 包格式。");
        bool vertex = r.ReadBoolean();
        string hash = Convert.ToHexString(r.ReadBytes(32));
        int Count(int limit)
        {
            int n = r.ReadInt32();
            return n >= 0 && n <= limit ? n : throw new InvalidDataException("shader 包字段越界。");
        }
        var uniforms = new ShaderUniform[Count(1024)];
        for (int i=0;i<uniforms.Length;i++) uniforms[i] = new(r.ReadString(),r.ReadString(),r.ReadInt32());
        var samplers = new string[Count(1024)];
        for (int i=0;i<samplers.Length;i++) samplers[i] = r.ReadString();
        int count = Count(16*1024*1024);
        byte[] bytes = r.ReadBytes(count);
        if (bytes.Length != count || count < 20 || source.ReadByte() != -1) throw new InvalidDataException("shader 包的字节码长度不符。");
        return new(vertex,hash,uniforms,samplers,bytes);
    }

    /// <summary>构造目标代码。保留声明顺序和 uniform 偏移，MSL 使用转换后的入口。</summary>
    public PackedShader Prepare(ShaderLibrary library, uint format)
    {
        string layout = string.Join<ShaderUniform>(";",Uniforms) + "|" + string.Join(";",Samplers);
        byte[] data = library.Prepare(SpirV,Vertex?0u:1u,format,layout).ToArray();
        return new(data,GpuBackend.EntryPointFor(format),Uniforms,Samplers,"",(PackedShaderFormat)format);
    }
}
