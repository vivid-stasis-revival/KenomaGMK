using System;
using System.Runtime.InteropServices;
using KenomaGMK.SDL3;

// 此处模拟拥有设备的宿主，确认引擎释放资源后同一设备仍可用于第二次加载。
internal static class GpuSmoke
{
    internal static void Run(string driver)
    {
        var format = driver switch { "metal" => 48u, "vulkan" => 2u, "direct3d12" => 8u,
            _ => throw new ArgumentException("未知驱动", nameof(driver)) };
        if (!SDL_Init(32)) throw Error();
        try
        {
            var selected = GpuBackend.CreateOffscreen(driver);
            if (!selected.Driver.Equals(driver, StringComparison.OrdinalIgnoreCase) ||
                selected.ShaderFormat != GpuBackend.ShaderFormatFor(driver))
                throw new Exception($"GpuBackend selection mismatch: {selected.Driver} / {selected.ShaderFormat}");
            nint device = selected.Handle;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    var description = new ProxyPipelineDescription(4);
                    var mode = i == 0 ? ShaderCompilationMode.Startup : ShaderCompilationMode.OnDemand;
                    var library = new ShaderLibrary(new(Mode:mode));
                    using var shaders = new ProxyShaders(device,library,description);
                    if (shaders.IsPrepared != (i == 0)) throw new Exception("启动与延迟准备状态不符");
                    var pipeline = shaders.PreparePipeline(description);
                    if (pipeline == 0 || pipeline != shaders.PreparePipeline(description))
                        throw new Exception("相同描述未复用管线");
                    PixelFixture.Run(device, shaders, inverse: false);
                    PixelFixture.Run(device, shaders, inverse: true);
                    PixelFixture.RunProjective(device, shaders);
                    if (i == 0 && (library.UnexpectedBuiltInShaderPreparations != 0 ||
                        library.UnexpectedBuiltInShaderCreations != 0 ||
                        library.UnexpectedBuiltInPipelineCreations != 0))
                        throw new Exception("启动模式下内置 Proxy 管线出现意外延迟创建");
                    if (shaders.Vertex == 0 || shaders.Fragment == 0) throw new Exception("空 shader 句柄");
                }
                Console.WriteLine($"{driver}: 2 cycles, masked source-alpha and inverse RGB frames passed (16 RGBA pixels each)");
            }
            finally { SDL_DestroyGPUDevice(device); }
        }
        finally { SDL_Quit(); }
    }

    private static Exception Error() => new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));

    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_Init(uint flags);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUDevice(uint formats, [MarshalAs(UnmanagedType.I1)] bool debug,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string driver);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_DestroyGPUDevice(nint device);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_Quit();
}
