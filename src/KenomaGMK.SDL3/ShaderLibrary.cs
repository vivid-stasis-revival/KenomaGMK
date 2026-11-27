#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace KenomaGMK.SDL3;

/// <summary>Startup 在初始化中准备程序；OnDemand 由宿主在首次使用前请求。</summary>
public enum ShaderCompilationMode { Startup, OnDemand }

/// <summary>运行时转换配置，CacheDirectory 可由移动宿主指定为自己的 caches 目录。</summary>
public sealed record ShaderCompilationOptions(ShaderCompilationMode Mode = ShaderCompilationMode.Startup,
    bool PersistentCache = true, bool PrewarmPipelines = true, string? CacheDirectory = null);

/// <summary>缓存后端字节码或 MSL 文本。实例由一条加载线程使用，GPU 句柄归渲染线程所有。</summary>
public sealed unsafe class ShaderLibrary
{
    private readonly Dictionary<string,byte[]> memory = new();
    private readonly string root;
    private readonly ShaderCompilationOptions options;
    /// <summary>此次设备初始化采用的编译配置。</summary>
    public ShaderCompilationOptions Options => options;
    private static readonly Lazy<bool> Initialized = new(() => Init() ? true : throw Error());
    private static readonly object CompilerLock = new();
    private const string Compiler = "SDL3_shadercross";
    /// <summary>从磁盘读取且校验通过的数量。</summary>
    public int Hits { get; private set; }
    /// <summary>实际执行后端转换的次数。</summary>
    public int Misses { get; private set; }
    /// <summary>最近一次请求的总用时，包括文件系统和转换。</summary>
    public TimeSpan LastDuration { get; private set; }

    public ShaderLibrary(ShaderCompilationOptions options)
    {
        this.options = options;
        string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") ??
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Library","Caches");
        root = Path.Combine(options.CacheDirectory ?? cache,"KenomaGMK","Cache","Shaders");
    }

    /// <summary>本机缓存文件占用的字节数。</summary>
    public long CacheBytes => Directory.Exists(root) ? new DirectoryInfo(root).EnumerateFiles("*.bin",SearchOption.AllDirectories).Sum(f=>f.Length) : 0;
    /// <summary>清除当前实例和磁盘产物，已创建的 GPU 对象仍由设备所有者释放。</summary>
    public void Clear()
    {
        memory.Clear();
        if (Directory.Exists(root)) foreach (var path in Directory.EnumerateFiles(root,"*.bin",SearchOption.AllDirectories)) File.Delete(path);
    }

    /// <summary>从统一 SPIR-V 得到 SDL 可接受的字节。MSL 末尾含 NUL。调用者不得修改返回内存。</summary>
    public ReadOnlyMemory<byte> Prepare(ReadOnlySpan<byte> spirv,uint stage,uint format,string layout,bool force = false)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            if (stage > 2 || spirv.Length < 20 || BitConverter.ToUInt32(spirv) != 0x07230203)
                throw new InvalidDataException("无效的 SPIR-V 程序或阶段。");
            string backend = format switch {2=>"Vulkan",8=>"D3D12",16=>"Metal",_=>throw new NotSupportedException()};
            // 固定 main 入口、无宏；源端编译选项已反映于精确的 SPIR-V 内容。
            string metadata = $"v1|cross-1ff05bec|{RuntimeInformation.RuntimeIdentifier}|{stage}|{backend}|{format}|main|default|{layout}|{Convert.ToHexString(SHA256.HashData(spirv))}";
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metadata)));
            if (!force && memory.TryGetValue(key,out var existing)) return existing;
            string path = Path.Combine(root,backend,key+".bin");
            byte[] result;
            if (format == 2) result = spirv.ToArray();
            else if (!force && options.PersistentCache && TryRead(path,key,out result)) Hits++;
            else
            {
                result = ConvertStage(spirv,stage,format);
                Misses++;
                if (options.PersistentCache)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try
                    {
                        using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        {
                            stream.Write(Convert.FromHexString(key));
                            stream.Write(SHA256.HashData(result));
                            stream.Write(result);
                        }
                        File.Move(temp,path,true);
                    }
                    finally { File.Delete(temp); }
                }
            }
            memory[key] = result;
            return result;
        }
        finally { LastDuration = Stopwatch.GetElapsedTime(start); }
    }

    private static bool TryRead(string path,string key,out byte[] result)
    {
        result = [];
        if (!File.Exists(path)) return false;
        byte[] file;
        try { file = File.ReadAllBytes(path); } catch (FileNotFoundException) { return false; }
        if (file.Length <= 64 || !file.AsSpan(0,32).SequenceEqual(Convert.FromHexString(key)) ||
            !file.AsSpan(32,32).SequenceEqual(SHA256.HashData(file.AsSpan(64)))) return false;
        result = file[64..];
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Info { public byte* Code; public nuint Size; public byte* Entry; public uint Stage, Props; }

    private static byte[] ConvertStage(ReadOnlySpan<byte> code,uint stage,uint format)
    {
        lock (CompilerLock)
        {
            _ = Initialized.Value;
            fixed (byte* data = code, entry = "main\0"u8)
            {
                var info = new Info {Code=data,Size=(nuint)code.Length,Entry=entry,Stage=stage};
                nuint size = 0;
                nint ptr = format == 16 ? Msl(&info) : Dxil(&info,&size);
                if (ptr == 0) throw Error();
                try
                {
                    if (format == 16) return Encoding.UTF8.GetBytes(Marshal.PtrToStringUTF8(ptr)!+"\0");
                    var result = new byte[checked((int)size)];
                    Marshal.Copy(ptr,result,0,result.Length);
                    return result;
                }
                finally { Free(ptr); }
            }
        }
    }
    private static Exception Error() => new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));
    [DllImport(Compiler,EntryPoint="SDL_ShaderCross_Init")][return:MarshalAs(UnmanagedType.I1)] private static extern bool Init();
    [DllImport(Compiler,EntryPoint="SDL_ShaderCross_TranspileMSLFromSPIRV")] private static extern nint Msl(Info* info);
    [DllImport(Compiler,EntryPoint="SDL_ShaderCross_CompileDXILFromSPIRV")] private static extern nint Dxil(Info* info,nuint* length);
    [DllImport(SdlLibrary.Name,EntryPoint="SDL_free")] private static extern void Free(nint ptr);
    [DllImport(SdlLibrary.Name)] private static extern nint SDL_GetError();
}
