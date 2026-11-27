using KenomaGMK.SDL3;
using System;
using System.IO;
using System.Linq;

internal static class ShaderCacheChecks
{
    // 此用例只需要运行时转译库。GPU 句柄及 pipeline 的寿命由另一个离屏用例验证。
    internal static void Run(string root)
    {
        var assembly = typeof(ShaderLibrary).Assembly;
        byte[] Read(string stage)
        {
            using var stream=assembly.GetManifestResourceStream($"proxy.{stage}.spv")!;
            byte[] bytes=new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        byte[] vertex=Read("vert"), fragment=Read("frag");
        var opts=new ShaderCompilationOptions(CacheDirectory:root);
        uint format=OperatingSystem.IsWindows()?8u:16u;
        var lib=new ShaderLibrary(opts);
        lib.Clear();
        var a=lib.Prepare(vertex,0,format,"v");
        lib.Prepare(fragment,1,format,"f");
        if (lib.Misses!=2 || lib.CacheBytes==0) throw new Exception("冷缓存");
        var hot=new ShaderLibrary(opts with {Mode=ShaderCompilationMode.OnDemand});
        if (!hot.Prepare(vertex,0,format,"v").Span.SequenceEqual(a.Span)) throw new Exception("磁盘恢复");
        hot.Prepare(fragment,1,format,"f");
        if (hot.Hits!=2) throw new Exception("跨实例命中");
        byte[] changed=(byte[])fragment.Clone();
        changed[8]^=1; // 只改变生成器 ID，着色器语义保持有效。
        hot.Prepare(changed,1,format,"f");
        hot.Prepare(vertex,0,format,"v");
        if(hot.Misses!=1 || hot.MemoryHits!=1) throw new Exception("单项失效");
        hot.Prepare(vertex,0,format,"v",true);
        if(hot.Misses!=2) throw new Exception("强制重建");
        foreach(string file in Directory.GetFiles(root,"*.bin",SearchOption.AllDirectories)) File.WriteAllBytes(file,[0]);
        var repaired=new ShaderLibrary(opts);
        repaired.Prepare(fragment,1,format,"f");
        if(repaired.Misses!=1)throw new Exception("损坏恢复");
        repaired.Clear();
        var ram=new ShaderLibrary(opts with {PersistentCache=false});
        ram.Prepare(vertex,0,format,"v");
        ram.SetMode(ShaderCompilationMode.OnDemand);
        ram.Prepare(vertex,0,format,"v");
        if(ram.Misses!=1 || ram.MemoryHits!=1 || ram.CacheBytes!=0)throw new Exception("禁用磁盘缓存");
        Console.WriteLine("Shader cache: cold, hot, stage invalidation, corruption, force, clear and memory-only passed");
    }
}
