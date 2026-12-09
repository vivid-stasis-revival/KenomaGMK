#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KenomaGMK.SDL3;

/// <summary>Startup 在初始化中准备程序；OnDemand 由宿主在首次使用前请求。</summary>
public enum ShaderCompilationMode { Startup, OnDemand }

/// <summary>运行时转换配置，CacheDirectory 可由移动宿主指定为自己的 caches 目录。</summary>
public sealed record ShaderCompilationOptions(ShaderCompilationMode Mode = ShaderCompilationMode.Startup,
    bool PersistentCache = true, bool PrewarmPipelines = true, string? CacheDirectory = null)
{
    /// <summary>读取宿主旁的 kenoma.json，或读取明确指定的文件。无配置文件时采用启动模式。</summary>
    public static ShaderCompilationOptions Load(string? file = null)
    {
        file ??= Environment.GetEnvironmentVariable("KENOMA_SHADER_CONFIG") ?? Path.Combine(AppContext.BaseDirectory,"kenoma.json");
        if (!File.Exists(file)) return new();
        using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
        if (!doc.RootElement.TryGetProperty("ShaderCompilation",out var node)) return new();
        return new(node.TryGetProperty("Mode",out var mode) ? Enum.Parse<ShaderCompilationMode>(mode.GetString()!,true) : ShaderCompilationMode.Startup,
            !node.TryGetProperty("PersistentCache",out var cache) || cache.GetBoolean(),
            !node.TryGetProperty("PrewarmPipelines",out var warm) || warm.GetBoolean(),
            node.TryGetProperty("CacheDirectory",out var directory) ? directory.GetString() : null);
    }
}

/// <summary>缓存后端字节码或 MSL 文本。实例由一条加载线程使用，GPU 句柄归渲染线程所有。</summary>
public sealed unsafe class ShaderLibrary
{
    private readonly Dictionary<string,byte[]> memory = new();
    private readonly string root;

    /// <summary>在加载线程上报告已完成的阶段、格式、缓存计数及耗时。</summary>
    public event Action<uint,uint,int,int,TimeSpan>? StagePrepared;
    private ShaderCompilationOptions options;
    /// <summary>此次设备初始化采用的编译配置。</summary>
    public ShaderCompilationOptions Options => options;
    private static readonly Lazy<bool> Initialized = new(() => (OperatingSystem.IsIOS() ? InitStatic() : Init()) ? true : throw Error());
    private static readonly object CompilerLock = new();
    private static readonly Lazy<string> Toolchain = new(() =>
    {
        if (OperatingSystem.IsIOS()) return "ios-d3e4f0f9fe1da6f8ac60679c2e06cdd4fa982d50564f6a92bda5ee19497ab6b3";
        string[] files = OperatingSystem.IsWindows()
            ? ["SDL3_shadercross.dll", "dxcompiler.dll", "dxil.dll", "spirv-cross.dll"]
            : ["libSDL3_shadercross.dylib"];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in files)
        {
            using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory,file));
            hash.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    });
    private const string Compiler = "SDL3_shadercross";
    private readonly HashSet<string> registeredKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> preparedKeys = new(StringComparer.Ordinal);
    private bool startupCompleted;
    private int pipelineCacheHits;

    /// <summary>已登记的着色器阶段请求次数。</summary>
    public int RegisteredShaderStages { get; private set; }
    /// <summary>成功准备过的唯一着色器阶段键数。</summary>
    public int PreparedShaderStages { get; private set; }
    /// <summary>阶段键的唯一数量；用于区分同一 SPIR-V 的不同布局或后端请求。</summary>
    public int UniqueShaderStageKeys { get; private set; }
    /// <summary>实际执行的非 Vulkan 后端转换数。</summary>
    public int BackendConversions { get; private set; }
    /// <summary>当前进程内直接复用的次数。</summary>
    public int MemoryHits { get; private set; }
    /// <summary>两次启动之间磁盘命中占磁盘查询和实际转换次数的比例。</summary>
    public double DiskHitRate => Hits + Misses == 0 ? 0 : (double)Hits/(Hits+Misses);
    /// <summary>更改后续预热策略，保留当前库缓存。</summary>
    public void SetMode(ShaderCompilationMode mode) => options = options with { Mode = mode };
    /// <summary>成功从持久化缓存恢复的数量。</summary>
    public int Hits { get; private set; }
    /// <summary>实际执行后端转换的次数。</summary>
    public int Misses { get; private set; }
    /// <summary>按需模式下调用阶段准备的次数。</summary>
    public int OnDemandShaderPreparations { get; private set; }
    /// <summary>由宿主实际创建的 SDL_GPUShader 数量。</summary>
    public int GpuShaderCreations { get; private set; }
    /// <summary>由宿主实际创建的 SDL_GPUGraphicsPipeline 数量。</summary>
    public int GraphicsPipelineCreations { get; private set; }
    /// <summary>命中内存或对象级管线缓存的次数。</summary>
    public int PipelineCacheHits => System.Threading.Volatile.Read(ref pipelineCacheHits);
    /// <summary>按需模式下实际创建的图形管线数量。</summary>
    public int OnDemandPipelineCreations { get; private set; }
    /// <summary>启动完成后仍发生的内置 shader 准备请求。</summary>
    public int UnexpectedBuiltInShaderPreparations { get; private set; }
    /// <summary>启动完成后仍发生的内置 GPU shader 创建数量。</summary>
    public int UnexpectedBuiltInShaderCreations { get; private set; }
    /// <summary>启动完成后仍发生的内置图形管线创建数量。</summary>
    public int UnexpectedBuiltInPipelineCreations { get; private set; }
    /// <summary>最近一次请求的总用时，包括文件系统和转换。</summary>
    public TimeSpan LastDuration { get; private set; }
    /// <summary>宿主已完成静态内置资源准备后调用；后续计数可用于发现游玩期间的遗漏。</summary>
    public void MarkStartupComplete()
    {
        lock (memory) startupCompleted = true;
    }
    /// <summary>启动阶段是否已经由宿主明确结束。</summary>
    public bool StartupCompleted
    {
        get { lock (memory) return startupCompleted; }
    }
    /// <summary>通知库一个阶段准备请求；GPU 句柄仍由宿主拥有。</summary>
    public void RecordShaderPreparation(bool onDemand, bool builtIn = true, bool unexpected = false)
    {
        lock (memory)
        {
            if (onDemand) OnDemandShaderPreparations++;
            if (builtIn && unexpected)
                UnexpectedBuiltInShaderPreparations++;
        }
    }
    /// <summary>通知库一个实际创建的 GPU shader。GPU 句柄仍由宿主拥有。</summary>
    public void RecordGpuShaderCreation(bool onDemand, bool builtIn = true, bool unexpected = false)
    {
        lock (memory)
        {
            GpuShaderCreations++;
            if (builtIn && unexpected)
                UnexpectedBuiltInShaderCreations++;
        }
    }
    /// <summary>通知库一个实际创建的图形管线。GPU 句柄仍由宿主拥有。</summary>
    public void RecordPipelineCreation(bool onDemand, bool builtIn = true, bool unexpected = false)
    {
        lock (memory)
        {
            GraphicsPipelineCreations++;
            if (onDemand) OnDemandPipelineCreations++;
            if (builtIn && unexpected && options.PrewarmPipelines)
                UnexpectedBuiltInPipelineCreations++;
        }
    }
    /// <summary>通知库命中已有的管线缓存；该路径位于每批次热路径，只做原子递增。</summary>
    public void RecordPipelineCacheHit()
    {
        System.Threading.Interlocked.Increment(ref pipelineCacheHits);
    }

    public ShaderLibrary(ShaderCompilationOptions options)
    {
        this.options = options;
        if (options.CacheDirectory != null && !Path.IsPathFullyQualified(options.CacheDirectory))
            throw new ArgumentException("缓存目录必须是绝对路径。", nameof(options));
        string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") ??
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Library","Caches");
        root = Path.Combine(options.CacheDirectory ?? cache,"KenomaGMK","Cache","Shaders");
    }

    /// <summary>本机缓存文件占用的字节数。</summary>
    public long CacheBytes
    {
        get
        {
            using var gate = CacheLock.Acquire(root);
            return Directory.Exists(root) ? new DirectoryInfo(root).EnumerateFiles("*.bin",SearchOption.AllDirectories).Sum(f=>f.Length) : 0;
        }
    }

    // 清理、统计和原子替换共用目录锁。进程异常结束后内核释放该锁。
    private sealed class CacheLock : IDisposable
    {
        readonly System.Threading.Mutex mutex;
        private CacheLock(string directory)
        {
            string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory)));
            mutex = new(false,"kenoma-shader-cache-"+id);
            try { mutex.WaitOne(); }
            catch (System.Threading.AbandonedMutexException) { /* 已获锁，读取时校验内容。 */ }
        }
        internal static CacheLock Acquire(string directory) => new(directory);
        public void Dispose() { mutex.ReleaseMutex(); mutex.Dispose(); }
    }
    /// <summary>清除当前实例和磁盘产物，已创建的 GPU 对象仍由设备所有者释放。</summary>
    public void Clear()
    {
        lock (memory)
        {
            using var gate = CacheLock.Acquire(root);
            memory.Clear();
            sourcePrograms.Clear();
            registeredKeys.Clear();
            preparedKeys.Clear();
            RegisteredShaderStages = 0;
            PreparedShaderStages = 0;
            UniqueShaderStageKeys = 0;
            startupCompleted = false;
            if (Directory.Exists(root))
                foreach (var path in Directory.EnumerateFiles(root,"*.bin",SearchOption.AllDirectories))
                    File.Delete(path);
        }
    }

    // Stage identity includes the MSL platform, even when source, entry and stage coincide.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<
        (string Source,bool Vertex,PackedShaderFormat Format,bool Ios), Lazy<PackedShader>> sourcePrograms = new();

    /// <summary>Resolve a source stage once per library, optionally from a packaged resource.
    /// Failed attempts are evicted so an installed resource or repaired compiler can be retried.</summary>
    public PackedShader ResolveSource(string source,bool vertex,PackedShaderFormat format,bool iosMsl=false,
        Func<PackedShader?>? packaged=null,bool requirePackage=false)
    {
        var key=(source,vertex,format,iosMsl);
        var program=sourcePrograms.GetOrAdd(key,_=>new Lazy<PackedShader>(()=>packaged?.Invoke() ??
            (requirePackage ? throw new FileNotFoundException("Required shader package missing.")
                            : ShaderSourceCompiler.Compile(source,vertex,format,this,iosMsl))));
        try {return program.Value;}
        catch {sourcePrograms.TryRemove(new(key,program));throw;}
    }

    /// <summary>从统一 SPIR-V 得到 SDL 可接受的字节。MSL 末尾含 NUL。调用者不得修改返回内存。</summary>
    public ReadOnlyMemory<byte> Prepare(ReadOnlySpan<byte> spirv,uint stage,uint format,string layout,bool force = false)
    {
        ReadOnlyMemory<byte> result;
        int hits, misses;
        TimeSpan elapsed;
        lock (memory)
        {
            result = PrepareLocked(spirv,stage,format,layout,force);
            hits = Hits;
            misses = Misses;
            elapsed = LastDuration;
        }
        StagePrepared?.Invoke(stage,format,hits,misses,elapsed);
        return result;
    }

    private ReadOnlyMemory<byte> PrepareLocked(ReadOnlySpan<byte> spirv,uint stage,uint format,string layout,bool force)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            if (stage > 2 || spirv.Length < 20 || BitConverter.ToUInt32(spirv) != 0x07230203)
                throw new InvalidDataException("无效的 SPIR-V 程序或阶段。");
            ValidateStage(spirv,stage);
            string backend = format switch {2=>"Vulkan",8=>"D3D12",16=>"Metal",_=>throw new NotSupportedException()};
            // 固定 main 入口、无宏；源端编译选项已反映于精确的 SPIR-V 内容。
            string compilerId = format == 2 ? "direct" : Toolchain.Value;
            string metadata = $"v2|{compilerId}|{RuntimeInformation.RuntimeIdentifier}|{stage}|{backend}|{format}|main|default|{layout}|{Convert.ToHexString(SHA256.HashData(spirv))}";
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metadata)));
            if (registeredKeys.Add(key))
            {
                UniqueShaderStageKeys = registeredKeys.Count;
            }
            RegisteredShaderStages++;
            if (!force && memory.TryGetValue(key,out var existing))
            {
                MemoryHits++;
                preparedKeys.Add(key);
                PreparedShaderStages = preparedKeys.Count;
                return existing;
            }
            string path = Path.Combine(root,backend,key+".bin");
            using var gate = options.PersistentCache && format != 2 ? CacheLock.Acquire(root) : null;
            byte[] result;
            if (format == 2) result = spirv.ToArray();
            else if (!force && options.PersistentCache && TryRead(path,key,out result)) Hits++;
            else
            {
                result = ConvertStage(spirv,stage,format);
                BackendConversions++;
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
            preparedKeys.Add(key);
            PreparedShaderStages = preparedKeys.Count;
            return result;
        }
        finally { LastDuration = Stopwatch.GetElapsedTime(start); }
    }

    private static void ValidateStage(ReadOnlySpan<byte> bytes,uint stage)
    {
        if (bytes.Length % 4 != 0) throw new InvalidDataException("SPIR-V 未按字对齐。");
        var words = MemoryMarshal.Cast<byte,uint>(bytes);
        uint model = stage switch {0=>0u,1=>4u,_=>5u};
        for (int i=5;i<words.Length;)
        {
            int count=(int)(words[i]>>16);
            if (count == 0 || count > words.Length-i) throw new InvalidDataException("SPIR-V 指令截断。");
            if ((words[i]&65535)==15 && count>=5 && words[i+1]==model &&
                bytes.Slice((i+3)*4,(count-3)*4).StartsWith("main\0"u8)) return;
            i+=count;
        }
        throw new InvalidDataException("SPIR-V 缺少匹配阶段的 main 入口。");
    }

    private static bool TryRead(string path,string key,out byte[] result)
    {
        result = [];
        if (!File.Exists(path)) return false;
        byte[] file;
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length <= 64 || stream.Length > 64L * 1024 * 1024) return false;
            file = new byte[(int)stream.Length];
            stream.ReadExactly(file);
        }
        catch (FileNotFoundException) { return false; }
        catch (EndOfStreamException) { return false; }
        if (!file.AsSpan(0,32).SequenceEqual(Convert.FromHexString(key)) ||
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
                nint ptr = format == 16 ? (OperatingSystem.IsIOS() ? MslStatic(&info) : Msl(&info)) : Dxil(&info,&size);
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
    [DllImport("__Internal",EntryPoint="SDL_ShaderCross_Init")][return:MarshalAs(UnmanagedType.I1)] private static extern bool InitStatic();
    [DllImport("__Internal",EntryPoint="SDL_ShaderCross_TranspileMSLFromSPIRV")] private static extern nint MslStatic(Info* info);
    [DllImport(Compiler,EntryPoint="SDL_ShaderCross_Init")][return:MarshalAs(UnmanagedType.I1)] private static extern bool Init();
    [DllImport(Compiler,EntryPoint="SDL_ShaderCross_TranspileMSLFromSPIRV")] private static extern nint Msl(Info* info);
    [DllImport(Compiler,EntryPoint="SDL_ShaderCross_CompileDXILFromSPIRV")] private static extern nint Dxil(Info* info,nuint* length);
    [DllImport(SdlLibrary.Name,EntryPoint="SDL_free")] private static extern void Free(nint ptr);
    [DllImport(SdlLibrary.Name)] private static extern nint SDL_GetError();
}
