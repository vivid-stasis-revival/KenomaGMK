using System;
using System.IO;
using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

/// <summary>借用宿主 SDL_GPUDevice，持有 Proxy 顶点与片段 shader。所有调用须在宿主渲染线程上进行。</summary>
public sealed unsafe partial class ProxyShaders : IDisposable
{
    private readonly nint device;
    private SpritePipelineCache pipelines;
    private readonly ShaderLibrary library;
    private nint vertex, fragment;
    private bool disposed;

    /// <summary>查询是否已创建两个 GPU shader，不触发准备。</summary>
    public bool IsPrepared => vertex != 0 && fragment != 0;

    /// <summary>顶点 shader 的借用句柄，在对象释放后失效。</summary>
    public nint Vertex { get { EnsureReady(); return vertex; } }

    /// <summary>片段 shader 的借用句柄，在对象释放后失效。</summary>
    public nint Fragment { get { EnsureReady(); return fragment; } }

    /// <summary>选用与设备兼容的内嵌资源。Metal 优先使用相应 SDK 的 MetalLib，其次使用离线生成的 MSL。失败会释放此前创建的 shader。</summary>
    /// <param name="device">已初始化的 SDL_GPUDevice 指针。宿主必须在本对象释放后再销毁设备。</param>
    public ProxyShaders(nint device) : this(device,new ShaderLibrary(ShaderCompilationOptions.Load())) { }

    public ProxyShaders(nint device, ShaderLibrary library, params ProxyPipelineDescription[] warmup)
    {
        if (device == 0) throw new ArgumentException("需要已初始化的 GPU Device。", nameof(device));
        this.device = device;
        this.library = library;
        if (library.Options.Mode == ShaderCompilationMode.Startup)
        {
            try
            {
                EnsureReady();
                if (library.Options.PrewarmPipelines)
                    foreach (var description in warmup) PreparePipeline(description);
            }
            catch { Dispose(); throw; }
        }
    }

    private void EnsureReady()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if (vertex != 0) return;
        var pack = SelectPack(SDL_GetGPUShaderFormats(device));
        vertex = Create(library,pack, "vert", 0, 0);
        try
        {
            fragment = Create(library,pack, "frag", 1, 1);
            pipelines = new SpritePipelineCache(device, vertex, fragment, false, true, library,
                builtIn: true, startupComplete: () => library.StartupCompleted);
        }
        catch
        {
            if (fragment != 0) SDL_ReleaseGPUShader(device, fragment);
            SDL_ReleaseGPUShader(device, vertex);
            vertex = fragment = 0;
            throw;
        }
    }

    private readonly record struct ShaderPack(string Prefix, string Extension, uint Format);

    private static ShaderPack SelectPack(uint formats)
    {
        if ((formats & 2) != 0) return new("", "spv", 2);
        if ((formats & 8) != 0) return new("", "cross", 8);

        bool mobile = OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst();
        string prefix = mobile ? "ios." : "macos.";
        // Catalyst、模拟器和 iOS 真机的二进制目标不同。未提供专属包时交由 Metal 编译对应的 MSL。
        bool compatibleSdk = OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() &&
            !RuntimeInformation.RuntimeIdentifier.Contains("simulator", StringComparison.OrdinalIgnoreCase);
        var assembly = typeof(ProxyShaders).Assembly;
        if (compatibleSdk && (formats & 32) != 0 &&
            assembly.GetManifestResourceInfo(prefix + "proxy.vert.metallib") != null &&
            assembly.GetManifestResourceInfo(prefix + "proxy.frag.metallib") != null)
            return new(prefix, "metallib", 32);
        if ((formats & 16) != 0) return new("", "cross", 16);
        throw new PlatformNotSupportedException($"缺少与 SDL shader 格式 0x{formats:X} 兼容的 Proxy 资源。");
    }

    private nint Create(ShaderLibrary library, ShaderPack pack, string stageName, uint stage, uint resourceCount)
    {
        bool convert = pack.Extension == "cross";
        var name = convert ? $"proxy.{stageName}.spv" : $"{pack.Prefix}proxy.{stageName}.{pack.Extension}";
        using var stream = typeof(ProxyShaders).Assembly.GetManifestResourceStream(name)
            ?? throw new FileNotFoundException("找不到内嵌 shader。请用对应 SDK 重新生成平台资源。", name);
        // SDL 按 C 字符串读取 MSL；已编译的字节码必须保留其准确长度。
        int length = checked((int)stream.Length);
        var code = new byte[checked(length + (pack.Format == 16 ? 1 : 0))];
        stream.ReadExactly(code.AsSpan(0, length));
        if (convert || pack.Format == 2)
        {
            code = library.Prepare(code.AsSpan(0,length),stage,pack.Format,$"samplers={resourceCount},uniforms={resourceCount}").ToArray();
            library.RecordShaderPreparation(
                library.Options.Mode == ShaderCompilationMode.OnDemand || library.StartupCompleted,
                builtIn: true, unexpected: library.StartupCompleted);
            Console.WriteLine($"[KenomaGMK] format={pack.Format} {stageName} cache hits={library.Hits} misses={library.Misses} {library.LastDuration.TotalMilliseconds:F2} ms");
        }
        ReadOnlySpan<byte> entryName = pack.Format is 16 or 32 ? "main0\0"u8 : "main\0"u8;
        fixed (byte* data = code, entry = entryName)
        {
            var info = new ShaderInfo
            {
                Length = (nuint)code.Length, Code = data, Entry = entry, Format = pack.Format,
                Stage = stage, Samplers = resourceCount, Uniforms = resourceCount
            };
            var shader = SDL_CreateGPUShader(device, &info);
            if (shader == 0) throw new InvalidOperationException(name + " " + Marshal.PtrToStringUTF8(SDL_GetError()));
            library.RecordGpuShaderCreation(
                library.Options.Mode == ShaderCompilationMode.OnDemand,
                builtIn: true, unexpected: library.StartupCompleted);
            return shader;
        }
    }

    /// <summary>通知 SDL 释放两个 shader。设备、窗口、命令缓冲和宿主管线均归调用方所有。</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pipelines?.Dispose();
        if (fragment != 0) SDL_ReleaseGPUShader(device, fragment);
        if (vertex != 0) SDL_ReleaseGPUShader(device, vertex);
        fragment = vertex = 0;
    }

    // SDL_GPUShaderCreateInfo 采用 C ABI 的顺序布局；properties 必须清零。
    [StructLayout(LayoutKind.Sequential)]
    private struct ShaderInfo
    {
        internal nuint Length;
        internal byte* Code;
        internal byte* Entry;
        internal uint Format, Stage, Samplers, StorageTextures, StorageBuffers, Uniforms, Properties;
    }

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint SDL_GetGPUShaderFormats(nint device);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUShader(nint device, ShaderInfo* info);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUShader(nint device, nint shader);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();
}
