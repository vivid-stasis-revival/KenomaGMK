using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using KenomaGMK.SDL3;
using KenomaGMK.Graphics;

// 4×4 离屏图像。蓝色背景上绘制半透明红色 Proxy，归一化遮罩隐藏左半边。
internal static unsafe partial class PixelFixture
{
    private static nint Check(nint handle)
    {
        if (handle == 0) throw new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));
        return handle;
    }

    internal static void Run(nint device, ProxyShaders shaders, bool inverse)
    {
        Stack<Action> cleanup = new();
        nint Own(nint handle, Action<nint, nint> release)
        {
            Check(handle);
            cleanup.Push(() => release(device, handle));
            return handle;
        }
        nint command = 0;
        try
        {
            using var attachments = new SurfaceGroup<Texture2D>(
                (w, h) => new Texture2D(device, w, h, 4, true, sampling: new(false, false)), t => t.Dispose());
            attachments.Ensure(8, 8, 1);
            attachments.Ensure(4, 4, 1);
            nint source = attachments[0].Handle;
            nint sampler = attachments[0].Sampler;
            attachments.Ensure(4, 4, 2);
            if (source != attachments[0].Handle || sampler != attachments[0].Sampler)
                throw new Exception("扩容重建了源附件或 sampler");
            nint target = attachments[1].Handle;
            GPUBufferCreateInfo buffer = new() { usage = 1, size = 6 * 32 };
            nint vertices = Own(SDL_CreateGPUBuffer(device, &buffer), SDL_ReleaseGPUBuffer);
            GPUTransferBufferCreateInfo transfer = new() { size = buffer.size };
            nint upload = Own(SDL_CreateGPUTransferBuffer(device, &transfer), SDL_ReleaseGPUTransferBuffer);
            transfer.size = 4 * 4 * 4;
            transfer.usage = 1;
            nint download = Own(SDL_CreateGPUTransferBuffer(device, &transfer), SDL_ReleaseGPUTransferBuffer);

            float* data = (float*)Check(SDL_MapGPUTransferBuffer(device, upload, 0));
            ReadOnlySpan<Vector2> positions = [new(0,0), new(1,0), new(0,1), new(0,1), new(1,0), new(1,1)];
            foreach (var pos in positions)
            {
                *data++ = 320 * pos.X; *data++ = 180 * pos.Y;
                *data++ = pos.X; *data++ = pos.Y;
                for (int channel = 0; channel < 4; channel++) *data++ = 1;
            }
            SDL_UnmapGPUTransferBuffer(device, upload);
            command = Check(SDL_AcquireGPUCommandBuffer(device));
            nint copy = Check(SDL_BeginGPUCopyPass(command));
            GPUTransferBufferLocation input = new() { transfer_buffer = upload };
            GPUBufferRegion region = new() { buffer = vertices, size = buffer.size };
            SDL_UploadToGPUBuffer(copy, &input, &region, 0);
            SDL_EndGPUCopyPass(copy);

            GPUColorTargetInfo attachment = new() { texture = source, load_op = 1, clear_color = new() { r = 1, a = .5f } };
            SDL_EndGPURenderPass(Check(SDL_BeginGPURenderPass(command, &attachment, 1, 0)));
            attachment.texture = target;
            attachment.clear_color = new() { b = 1, a = 1 };
            nint pass = Check(SDL_BeginGPURenderPass(command, &attachment, 1, 0));
            try
            {
                ProxyUniforms mask = new(new(0, 10, 0, 0), new(0, 10, 0, 0), new(0, 0, inverse ? 0 : .5f, 0), default);
                // NVS 的反色斩击要求 RGB 使用反目标色，alpha 仍用 One / InverseSourceAlpha。
                var pipeline = inverse
                    ? new ProxyPipelineDescription(4, 32, BlendFactor.InverseDestinationColor, BlendFactor.Zero)
                    : new ProxyPipelineDescription(4);
                shaders.Draw(command, pass, pipeline, vertices, source, sampler, mask, 0, 6);
            }
            finally { SDL_EndGPURenderPass(pass); }

            copy = Check(SDL_BeginGPUCopyPass(command));
            GPUTextureRegion entire = new() { texture = target, w = 4, h = 4, d = 1 };
            GPUTextureTransferInfo output = new() { transfer_buffer = download, pixels_per_row = 4, rows_per_layer = 4 };
            SDL_DownloadFromGPUTexture(copy, &entire, &output);
            SDL_EndGPUCopyPass(copy);
            var submitted = command;
            command = 0;
            nint fence = Own(SDL_SubmitGPUCommandBufferAndAcquireFence(submitted), SDL_ReleaseGPUFence);
            if (SDL_WaitForGPUFences(device, 1, &fence, 1) == 0) Check(0);

            byte* pixels = (byte*)Check(SDL_MapGPUTransferBuffer(device, download, 0));
            try
            {
                for (int i = 0; i < 16; i++)
                {
                    bool masked = i % 4 < 2;
                    int red = inverse ? 255 : masked ? 0 : 128;
                    int blue = inverse ? 0 : masked ? 255 : 127;
                    var px = pixels + 4*i;
                    // RGBA8 的透明度量化再混合，RGB 允许半个量化台阶在两次舍入中累积到 1。
                    if (Math.Abs(px[0]-red)>1 || px[1]!=0 || Math.Abs(px[2]-blue)>1 || px[3]!=255)
                        throw new Exception($"像素 {i} 实际 RGBA({px[0]}, {px[1]}, {px[2]}, {px[3]})");
                }
            }
            finally { SDL_UnmapGPUTransferBuffer(device, download); }
        }
        finally
        {
            if (command != 0) SDL_CancelGPUCommandBuffer(command);
            while (cleanup.TryPop(out var release)) release();
        }
    }
}
