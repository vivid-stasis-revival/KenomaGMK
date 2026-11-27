using System;
using System.IO;
using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

/// <summary>借用宿主 SDL_GPUDevice，持有 Proxy 顶点与片段 shader。所有调用须在宿主渲染线程上进行。</summary>
public sealed unsafe partial class ProxyShaders : IDisposable
{
    private readonly nint device;
    private readonly SpritePipelineCache pipelines;

    /// <summary>顶点 shader 的借用句柄，在对象释放后失效。</summary>
    public nint Vertex { get; private set; }

    /// <summary>片段 shader 的借用句柄，在对象释放后失效。</summary>
    public nint Fragment { get; private set; }

    /// <summary>选用与设备兼容的内嵌资源。Metal 优先使用相应 SDK 的 MetalLib，其次使用离线生成的 MSL。失败会释放此前创建的 shader。</summary>
    /// <param name="device">已初始化的 SDL_GPUDevice 指针。宿主必须在本对象释放后再销毁设备。</param>
    public ProxyShaders(nint device)
    {
        if (device == 0) throw new ArgumentException("需要已初始化的 GPU Device。", nameof(device));
        this.device = device;
        var pack = SelectPack(SDL_GetGPUShaderFormats(device));
        Vertex = Create(pack, "vert", 0, 0);
        try
        {
            Fragment = Create(pack, "frag", 1, 1);
            pipelines = new SpritePipelineCache(device, Vertex, Fragment, false, true);
        }
        catch
        {
            if (Fragment != 0) SDL_ReleaseGPUShader(device, Fragment);
            SDL_ReleaseGPUShader(device, Vertex);
            throw;
        }
    }

    private readonly record struct ShaderPack(string Prefix, string Extension, uint Format);

    private static ShaderPack SelectPack(uint formats)
    {
        if ((formats & 2) != 0) return new("", "spv", 2);
        if ((formats & 8) != 0) return new("windows.", "dxil", 8);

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
        if ((formats & 16) != 0) return new(prefix, "metal", 16);
        throw new PlatformNotSupportedException($"缺少与 SDL shader 格式 0x{formats:X} 兼容的 Proxy 资源。");
    }

    private nint Create(ShaderPack pack, string stageName, uint stage, uint resourceCount)
    {
        var name = $"{pack.Prefix}proxy.{stageName}.{pack.Extension}";
        using var stream = typeof(ProxyShaders).Assembly.GetManifestResourceStream(name)
            ?? throw new FileNotFoundException("找不到内嵌 shader。请用对应 SDK 重新生成平台资源。", name);
        // SDL 按 C 字符串读取 MSL；已编译的字节码必须保留其准确长度。
        int length = checked((int)stream.Length);
        var code = new byte[checked(length + (pack.Format == 16 ? 1 : 0))];
        stream.ReadExactly(code.AsSpan(0, length));
        ReadOnlySpan<byte> entryName = pack.Format is 16 or 32 ? "main0\0"u8 : "main\0"u8;
        fixed (byte* data = code, entry = entryName)
        {
            var info = new ShaderInfo
            {
                Length = (nuint)code.Length, Code = data, Entry = entry, Format = pack.Format,
                Stage = stage, Samplers = resourceCount, Uniforms = resourceCount
            };
            var shader = SDL_CreateGPUShader(device, &info);
            return shader != 0 ? shader : throw new InvalidOperationException(name + " " + Marshal.PtrToStringUTF8(SDL_GetError()));
        }
    }

    /// <summary>通知 SDL 释放两个 shader。设备、窗口、命令缓冲和宿主管线均归调用方所有。</summary>
    public void Dispose()
    {
        pipelines.Dispose();
        if (Fragment != 0) SDL_ReleaseGPUShader(device, Fragment);
        if (Vertex != 0) SDL_ReleaseGPUShader(device, Vertex);
        Fragment = Vertex = 0;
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
