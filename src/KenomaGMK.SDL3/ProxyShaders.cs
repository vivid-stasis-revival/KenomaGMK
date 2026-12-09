using System;
using System.IO;
using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

/// <summary>借用宿主 SDL_GPUDevice，持有 Proxy 顶点与片段 shader。所有调用须在宿主渲染线程上进行。</summary>
public sealed unsafe partial class ProxyShaders : IDisposable
{
    private readonly nint device;
    private SpritePipelineCache pipelines, projectivePipelines;
    private readonly ShaderLibrary library;
    private nint vertex, projectiveVertex, fragment;
    private bool disposed;

    /// <summary>查询是否已创建全部内置 Proxy GPU shader，不触发准备。</summary>
    public bool IsPrepared => vertex != 0 && projectiveVertex != 0 && fragment != 0;

    /// <summary>顶点 shader 的借用句柄，在对象释放后失效。</summary>
    public nint Vertex { get { EnsureReady(); return vertex; } }

    /// <summary>齐次透视顶点 shader 的借用句柄，在对象释放后失效。</summary>
    public nint ProjectiveVertex { get { EnsureReady(); return projectiveVertex; } }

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
                    foreach (var description in warmup)
                    {
                        PreparePipeline(description);
                        PrepareProjectivePipeline(description);
                    }
            }
            catch { Dispose(); throw; }
        }
    }

    private void EnsureReady()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if (vertex != 0) return;
        uint formats = SDL_GetGPUShaderFormats(device);
        var pack = SelectPack(formats);
        vertex = Create(library,pack, "vert", 0, 0);
        try
        {
            projectiveVertex = CreatePortableSpirV(library, formats, "proxy_projective.vert.spv", 0, 0, 1);
            fragment = Create(library,pack, "frag", 1, 1);
            pipelines = new SpritePipelineCache(device, vertex, fragment, false, true, library,
                builtIn: true, startupComplete: () => library.StartupCompleted);
            projectivePipelines = new SpritePipelineCache(device, projectiveVertex, fragment, false, true, library,
                builtIn: true, startupComplete: () => library.StartupCompleted);
        }
        catch
        {
            pipelines?.Dispose();
            projectivePipelines?.Dispose();
            pipelines = projectivePipelines = null!;
            if (fragment != 0) SDL_ReleaseGPUShader(device, fragment);
            if (projectiveVertex != 0) SDL_ReleaseGPUShader(device, projectiveVertex);
            SDL_ReleaseGPUShader(device, vertex);
            vertex = projectiveVertex = fragment = 0;
            throw;
        }
    }

    private nint CreatePortableSpirV(ShaderLibrary library, uint formats, string resourceName, uint stage, uint samplers, uint uniforms)
    {
        uint format = (formats & 2) != 0 ? 2u : (formats & 8) != 0 ? 8u : (formats & 16) != 0 ? 16u
            : throw new PlatformNotSupportedException($"缺少与 SDL shader 格式 0x{formats:X} 兼容的 Proxy 透视资源。");
        using var stream = typeof(ProxyShaders).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException("找不到内嵌 shader。", resourceName);
        byte[] spirv = new byte[checked((int)stream.Length)];
        stream.ReadExactly(spirv);
        var code = library.Prepare(spirv, stage, format, $"samplers={samplers},uniforms={uniforms}");
        bool late = library.Options.Mode == ShaderCompilationMode.OnDemand || library.StartupCompleted;
        library.RecordShaderPreparation(late, builtIn: true, unexpected: library.StartupCompleted);
        var shader = ShaderStage.Create(device, code.Span, format == 16 ? "main0" : "main",
            format, stage, samplers, uniforms, resourceName);
        library.RecordGpuShaderCreation(library.Options.Mode == ShaderCompilationMode.OnDemand,
            builtIn: true, unexpected: library.StartupCompleted);
        return shader;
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
        var shader = ShaderStage.Create(device, code, pack.Format is 16 or 32 ? "main0" : "main",
            pack.Format, stage, resourceCount, resourceCount, name);
        library.RecordGpuShaderCreation(library.Options.Mode == ShaderCompilationMode.OnDemand,
            builtIn: true, unexpected: library.StartupCompleted);
        return shader;
    }

    /// <summary>通知 SDL 释放内置 Proxy shader。设备、窗口、命令缓冲和宿主管线均归调用方所有。</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pipelines?.Dispose();
        projectivePipelines?.Dispose();
        if (fragment != 0) SDL_ReleaseGPUShader(device, fragment);
        if (projectiveVertex != 0) SDL_ReleaseGPUShader(device, projectiveVertex);
        if (vertex != 0) SDL_ReleaseGPUShader(device, vertex);
        fragment = projectiveVertex = vertex = 0;
    }

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint SDL_GetGPUShaderFormats(nint device);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUShader(nint device, nint shader);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();
}
