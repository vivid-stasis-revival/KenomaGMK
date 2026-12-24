using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

/// <summary>纹理关联的独占 sampler 选项；未提供时由宿主绑定其共享 sampler。</summary>
/// <param name="Repeat">开启后采用重复寻址，否则钳制到边缘。</param>
/// <param name="Linear">开启后采用线性缩放过滤，否则采用最近邻。</param>
public readonly record struct TextureSampling(bool Repeat, bool Linear);

/// <summary>借入 SDL 设备，独占单采样二维纹理及可选 sampler。在渲染线程使用并在设备销毁前释放。</summary>
public sealed unsafe class Texture2D : IDisposable
{
    private readonly nint device;
    /// <summary>二维纹理借用句柄，Dispose 后为零。</summary>
    public nint Handle { get; private set; }
    /// <summary>独占 sampler 的借用句柄，未请求或已释放时为零。</summary>
    public nint Sampler { get; private set; }

    /// <summary>只创建资源；像素上传、内容初始化、渲染通道和命令提交由宿主控制。</summary>
    /// <param name="device">宿主创建的有效 SDL_GPUDevice。</param>
    /// <param name="width">基础 mip 宽度，单位为像素。</param>
    /// <param name="height">基础 mip 高度，单位为像素。</param>
    /// <param name="format">SDL_GPUTextureFormat。双方的 RGBA8 UNORM 数值为 4。</param>
    /// <param name="target">额外允许作为颜色附件，纹理始终允许采样。</param>
    /// <param name="levels">包括基础级在内的 mip 总数。</param>
    /// <param name="sampling">需要纹理自带 sampler 时提供。</param>
    public Texture2D(nint device, int width, int height, uint format, bool target,
        int levels = 1, TextureSampling? sampling = null)
    {
        this.device = device;
        Handle = CreateHandle(device,width,height,format,target,levels);
        if (sampling is not { } options) return;
        try { Sampler = CreateSampler(device,options,levels); }
        catch { Dispose(); throw; }
    }

    /// <summary>Creates an independently owned SDL texture. The caller must release it before destroying the device.</summary>
    public static nint CreateHandle(nint device,int width,int height,uint format,bool target,int levels=1)
    {
        if (device == 0) throw new ArgumentException("设备句柄必须有效。", nameof(device));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfZero(format);
        if (levels < 1 || levels > 1 + BitOperations.Log2((uint)Math.Max(width, height)))
            throw new ArgumentOutOfRangeException(nameof(levels));
        TextureInfo info = new()
        {
            Format = format, Usage = target ? 3u : 1u, Width = (uint)width, Height = (uint)height,
            Layers = 1, Levels = (uint)levels
        };
        return Check(SDL_CreateGPUTexture(device, &info));
    }

    /// <summary>Creates an independently owned sampler, suitable for reuse across images on one device.</summary>
    public static nint CreateSampler(nint device,TextureSampling options,int levels=1)
    {
        if(device==0) throw new ArgumentException("Invalid GPU device.",nameof(device));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(levels);
        uint filter = options.Linear ? 1u : 0u;
        uint address = options.Repeat ? 0u : 2u;
        SamplerInfo sampler = new()
        {
            MinFilter = filter, MagFilter = filter, MipmapMode = levels > 1 ? 1u : 0u,
            AddressU = address, AddressV = address, AddressW = address, MaxLod = levels - 1
        };
        return Check(SDL_CreateGPUSampler(device, &sampler));
    }

    /// <summary>通知 SDL 回收自有资源；调用前宿主须清除尚未记录到命令缓冲的引用。</summary>
    public void Dispose()
    {
        if (Sampler != 0) SDL_ReleaseGPUSampler(device, Sampler);
        if (Handle != 0) SDL_ReleaseGPUTexture(device, Handle);
        Handle = Sampler = 0;
    }

    /// <summary>Synchronously download an RGBA8 GPU texture into managed memory for diagnostics/verification.</summary>
    public static byte[] DownloadRgba8(nint device, nint texture, int width, int height)
    {
        if (device == 0) throw new ArgumentException("Invalid GPU device.", nameof(device));
        if (texture == 0) throw new ArgumentException("Invalid GPU texture.", nameof(texture));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        uint tightRowBytes = checked((uint)(width * 4));
        uint rowPitch = (tightRowBytes + 255u) & ~255u;
        uint pixelsPerRow = rowPitch / 4u;
        uint transferSize = checked(rowPitch * (uint)height);
        TransferBufferInfo transferInfo = new() { Usage = 1u, Size = transferSize };
        nint transfer = Check(SDL_CreateGPUTransferBuffer(device, &transferInfo));
        try
        {
            nint cmd = Check(SDL_AcquireGPUCommandBuffer(device));
            nint fence = 0;
            try
            {
                nint copy = Check(SDL_BeginGPUCopyPass(cmd));
                TextureRegion region = new() { Texture = texture, Width = (uint)width, Height = (uint)height, Depth = 1u };
                TextureTransferInfo dest = new() { TransferBuffer = transfer, PixelsPerRow = pixelsPerRow, RowsPerLayer = (uint)height };
                SDL_DownloadFromGPUTexture(copy, &region, &dest);
                SDL_EndGPUCopyPass(copy);
                fence = Check(SDL_SubmitGPUCommandBufferAndAcquireFence(cmd));
                cmd = 0;
                if (SDL_WaitForGPUFences(device, 1, &fence, 1) == 0)
                    throw new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));
            }
            finally
            {
                if (cmd != 0) SDL_CancelGPUCommandBuffer(cmd);
                if (fence != 0) SDL_ReleaseGPUFence(device, fence);
            }

            nint mapped = Check(SDL_MapGPUTransferBuffer(device, transfer, 0));
            try
            {
                byte[] pixels = new byte[checked((int)(tightRowBytes * (uint)height))];
                if (rowPitch == tightRowBytes)
                {
                    Marshal.Copy(mapped, pixels, 0, pixels.Length);
                }
                else
                {
                    int rowLen = (int)tightRowBytes;
                    for (int y = 0; y < height; y++)
                        Marshal.Copy(mapped + y * (int)rowPitch, pixels, y * rowLen, rowLen);
                }
                return pixels;
            }
            finally
            {
                SDL_UnmapGPUTransferBuffer(device, transfer);
            }
        }
        finally
        {
            SDL_ReleaseGPUTransferBuffer(device, transfer);
        }
    }

    private static nint Check(nint handle) => handle != 0 ? handle :
        throw new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));

    // SDL_gpu.h 定义的 C ABI。未使用的布尔值、属性与填充字节均置零。
    [StructLayout(LayoutKind.Sequential)]
    private struct TextureInfo
    {
        internal uint Type, Format, Usage, Width, Height, Layers, Levels, Samples, Properties;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct SamplerInfo
    {
        internal uint MinFilter, MagFilter, MipmapMode, AddressU, AddressV, AddressW;
        internal float LodBias, MaxAnisotropy;
        internal uint CompareOp;
        internal float MinLod, MaxLod;
        internal byte EnableAnisotropy, EnableCompare, Padding1, Padding2;
        internal uint Properties;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TransferBufferInfo
    {
        internal uint Usage, Size, Properties;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TextureRegion
    {
        internal nint Texture;
        internal uint MipLevel, Layer, X, Y, Z, Width, Height, Depth;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TextureTransferInfo
    {
        internal nint TransferBuffer;
        internal uint Offset, PixelsPerRow, RowsPerLayer;
    }
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUTexture(nint device, TextureInfo* info);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUSampler(nint device, SamplerInfo* info);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUTexture(nint device, nint texture);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUSampler(nint device, nint sampler);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUTransferBuffer(nint device, TransferBufferInfo* info);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUTransferBuffer(nint device, nint buffer);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_MapGPUTransferBuffer(nint device, nint buffer, byte cycle);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_UnmapGPUTransferBuffer(nint device, nint buffer);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_AcquireGPUCommandBuffer(nint device);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SDL_CancelGPUCommandBuffer(nint command);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_BeginGPUCopyPass(nint command);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_EndGPUCopyPass(nint pass);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_DownloadFromGPUTexture(nint pass, TextureRegion* source, TextureTransferInfo* dest);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_SubmitGPUCommandBufferAndAcquireFence(nint command);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SDL_WaitForGPUFences(nint device, byte all, nint* fences, uint count);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUFence(nint device, nint fence);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();
}
