using System.Runtime.InteropServices;

// 此测试宿主只申请离屏附件及上传、下载缓冲。
internal static unsafe partial class PixelFixture
{

    [StructLayout(LayoutKind.Sequential)]
    private struct GPUBufferCreateInfo
    {
        /// <summary>创建时允许的 GPU 缓冲区用途标志。</summary>
        public uint usage;
        /// <summary>缓冲区容量，单位为字节。</summary>
        public uint size;
        /// <summary>扩展属性的 SDL_PropertiesID，无扩展时为 0。</summary>
        public uint props;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GPUTransferBufferCreateInfo
    {
        /// <summary>传输方向，用于上传或下载。</summary>
        public uint usage;
        /// <summary>缓冲区容量，单位为字节。</summary>
        public uint size;
        /// <summary>扩展属性的 SDL_PropertiesID，无扩展时为 0。</summary>
        public uint props;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct GPUTextureRegion
    {
        /// <summary>参与复制的纹理。</summary>
        public nint texture;
        /// <summary>目标 mip 级别索引。</summary>
        public uint mip_level;
        /// <summary>目标层索引。</summary>
        public uint layer;
        /// <summary>区域左边界。</summary>
        public uint x;
        /// <summary>区域上边界。</summary>
        public uint y;
        /// <summary>区域前边界。</summary>
        public uint z;
        /// <summary>区域宽度。</summary>
        public uint w;
        /// <summary>区域高度。</summary>
        public uint h;
        /// <summary>区域深度。</summary>
        public uint d;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GPUTextureTransferInfo
    {
        /// <summary>图像数据所在的传输缓冲区。</summary>
        public nint transfer_buffer;
        /// <summary>首个像素的字节偏移。</summary>
        public uint offset;
        /// <summary>相邻行起点相隔的像素数。</summary>
        public uint pixels_per_row;
        /// <summary>相邻层起点相隔的行数。</summary>
        public uint rows_per_layer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GPUTransferBufferLocation
    {
        /// <summary>参与复制的传输缓冲区。</summary>
        public nint transfer_buffer;
        /// <summary>数据起始字节偏移。</summary>
        public uint offset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GPUBufferRegion
    {
        /// <summary>参与复制的缓冲区。</summary>
        public nint buffer;
        /// <summary>区域首字节偏移。</summary>
        public uint offset;
        /// <summary>区域长度，单位为字节。</summary>
        public uint size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GPUColorTargetInfo
    {
        /// <summary>用作颜色附件的纹理。</summary>
        public nint texture;
        /// <summary>颜色附件使用的 mip 级别。</summary>
        public uint mip_level;
        /// <summary>数组层索引或三维深度切片。</summary>
        public uint layer_or_depth_plane;
        /// <summary>以 CLEAR 开始渲染时写入的颜色。</summary>
        public FColor clear_color;
        /// <summary>渲染开始时如何处理附件的原内容。</summary>
        public uint load_op;
        /// <summary>渲染结束时如何保存附件内容。</summary>
        public uint store_op;
        /// <summary>多重采样解析结果的目标纹理。</summary>
        public nint resolve_texture;
        /// <summary>接收解析结果的 mip 级别。</summary>
        public uint resolve_mip_level;
        /// <summary>接收解析结果的纹理层。</summary>
        public uint resolve_layer;
        /// <summary>启用时允许 SDL 在附件已绑定且无需加载旧内容时轮换纹理。</summary>
        public byte cycle;
        /// <summary>解析目标仍被绑定时是否允许轮换。</summary>
        public byte cycle_resolve_texture;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding1;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FColor
    {
        /// <summary>依次为红、绿、蓝及不透明度的浮点分量。</summary>
        public float r, g, b, a;
    }
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUBuffer(nint device, GPUBufferCreateInfo* info);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUTransferBuffer(nint device, GPUTransferBufferCreateInfo* info);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUBuffer(nint device, nint buffer);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUTransferBuffer(nint device, nint buffer);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_MapGPUTransferBuffer(nint device, nint buffer, byte cycle);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_UnmapGPUTransferBuffer(nint device, nint buffer);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_AcquireGPUCommandBuffer(nint device);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SDL_CancelGPUCommandBuffer(nint command);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_BeginGPUCopyPass(nint command);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_EndGPUCopyPass(nint pass);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_UploadToGPUBuffer(nint pass, GPUTransferBufferLocation* source, GPUBufferRegion* dest, byte cycle);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_DownloadFromGPUTexture(nint pass, GPUTextureRegion* source, GPUTextureTransferInfo* dest);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_BeginGPURenderPass(nint command, GPUColorTargetInfo* targets, uint count, nint depth);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_EndGPURenderPass(nint pass);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_SubmitGPUCommandBufferAndAcquireFence(nint command);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern byte SDL_WaitForGPUFences(nint device, byte all, nint* fences, uint count);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUFence(nint device, nint fence);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();
}
