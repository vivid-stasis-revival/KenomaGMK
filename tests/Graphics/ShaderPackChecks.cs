using System;
using System.IO;
using System.Linq;
using System.Text;
using KenomaGMK.SDL3;

// 使用独立 BinaryWriter 写入原协议，避免由一个编解码器同时生成两端期望值。
internal static class ShaderPackChecks
{
    private const string Source = "测试\r\nshader";
    private const string Msl = "fragment float4 painted() { return float4(1); }";
    internal static void Run()
    {
        foreach (var (kind,format) in new[] {
            (ShaderPackKind.Mobile,PackedShaderFormat.SpirV),
            (ShaderPackKind.Mobile,PackedShaderFormat.Msl),
            (ShaderPackKind.Switch,PackedShaderFormat.SpirV)})
        {
            var fixture = Original(kind,format);
            using var input = new MemoryStream(fixture);
            var parsed = ShaderPack.Read(input,kind,Source,false,format);
            if (parsed.Entry != "painted" || parsed.Uniforms[0] != new ShaderUniform("t","float",0) ||
                parsed.Uniforms[1].Offset != 16 || !parsed.Samplers.SequenceEqual(new[]{"base","noise"}))
                throw new Exception("载荷绑定错位");
            using var output = new MemoryStream();
            ShaderPack.Write(output,kind,Source,false,parsed);
            if (!fixture.AsSpan().SequenceEqual(output.ToArray())) throw new Exception("不能逐字节回写 v1");
            Reject(fixture[..^1],kind,format);
            Reject([..fixture,0],kind,format);
            Reject(fixture,kind,format,"wrong");
            Reject(fixture,kind,format,vertex:true);
            var bad = (byte[])fixture.Clone();
            bad[4] = 2;
            Reject(bad,kind,format);
            bad = (byte[])fixture.Clone();
            bad[^parsed.Code.Length] ^= 3;
            Reject(bad,kind,format);
            Reject(Original(kind,format,1025),kind,format);
            Reject(Original(kind,format,-1),kind,format);
        }

        var desktop = GameMakerShader.AdaptGml("#version 330 core\nout vec4 fragColor;void main(){fragColor=vec4(1);}");
        var legacy = GameMakerShader.AdaptGml("// out vec4 fragColor;\nvoid main(){gl_FragColor=vec4(1);}");
        if (desktop.Split("out vec4 fragColor;").Length != 2 || !legacy.StartsWith("#version 450\nout vec4 fragColor;"))
            throw new Exception("片段输出声明修复失败");
        Console.WriteLine("ShaderPack: three v1 layouts, bounds, identity, corruption and legacy GLSL passed");
    }

    private static void Reject(byte[] bytes, ShaderPackKind kind, PackedShaderFormat format,
        string source=Source, bool vertex=false)
    {
        try { using var stream = new MemoryStream(bytes); ShaderPack.Read(stream,kind,source,vertex,format); }
        catch (IOException) { return; }
        catch (InvalidDataException) { return; }
        throw new Exception("错误接受损坏或错配的包");
    }

    private static byte[] Original(ShaderPackKind kind, PackedShaderFormat format,int uniforms=2)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream,Encoding.UTF8,true);
        w.Write(kind==ShaderPackKind.Mobile?0x48534D4B:0x5053474B);
        w.Write(1);
        if(kind==ShaderPackKind.Mobile)w.Write((uint)format);
        w.Write(false);w.Write(Source);w.Write("painted");w.Write(uniforms);
        w.Write("t");w.Write("float");w.Write(0);w.Write("color");w.Write("vec4");w.Write(16);
        w.Write(2);w.Write("base");w.Write("noise");w.Write(Msl);
        byte[] payload=format==PackedShaderFormat.Msl?Encoding.UTF8.GetBytes(Msl+"\0"):new byte[20];
        if(format==PackedShaderFormat.SpirV)new byte[]{3,2,35,7}.CopyTo(payload,0);
        w.Write(payload.Length);w.Write(payload);w.Flush();
        return stream.ToArray();
    }

    internal static void Corpus(string directory)
    {
        int count=0;
        foreach(var path in Directory.EnumerateFiles(directory,"*",SearchOption.AllDirectories))
        {
            var ext=Path.GetExtension(path);
            if(ext is not (".kgms" or ".kgsp"))continue;
            var kind=ext==".kgms"?ShaderPackKind.Mobile:ShaderPackKind.Switch;
            using var stream=File.OpenRead(path);
            using var header=new BinaryReader(stream,Encoding.UTF8,true);
            header.ReadInt32();header.ReadInt32();
            var format=kind==ShaderPackKind.Mobile?(PackedShaderFormat)header.ReadUInt32():PackedShaderFormat.SpirV;
            bool vertex=header.ReadBoolean();
            string source=header.ReadString();
            if(ShaderPack.Key(source,vertex)!=Path.GetFileNameWithoutExtension(path))throw new Exception("文件键错误: "+path);
            stream.Position=0;
            var parsed=ShaderPack.Read(stream,kind,source,vertex,format);
            using var copy=new MemoryStream();
            ShaderPack.Write(copy,kind,source,vertex,parsed);
            if(!copy.ToArray().AsSpan().SequenceEqual(File.ReadAllBytes(path)))throw new Exception("回写错误: "+path);
            count++;
        }
        if(count==0)throw new InvalidOperationException("没有可验证的 KGSP/KMSH 文件");
        Console.WriteLine($"ShaderPack corpus: {count} exact round trips");
    }
}
