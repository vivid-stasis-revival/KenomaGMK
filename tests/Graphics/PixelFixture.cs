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

            SDL_EndGPURenderPass(ColorPass.Begin(command,source,new(1,0,0,.5f)));
            var encoder = new SpriteBatchEncoder(command);
            encoder.Begin(target,new(0,0,1,1),4,4);
            try
            {
                ProxyUniforms mask = new(new(0, 10, 0, 0), new(0, 10, 0, 0), new(0, 0, inverse ? 0 : .5f, 0), default);
                // NVS 的反色斩击要求 RGB 使用反目标色，alpha 仍用 One / InverseSourceAlpha。
                var pipeline = inverse
                    ? new ProxyPipelineDescription(4, 32, BlendFactor.InverseDestinationColor, BlendFactor.Zero)
                    : new ProxyPipelineDescription(4);
                // Alternate transient proxy bindings and borrowed material snapshots. The
                // second row must restore its bindings even when the pipeline is identical.
                var snapshot = MemoryMarshal.AsBytes(new[] { mask }.AsSpan()).ToArray();
                var bindings = new[] { new SurfacePass.Binding(source, sampler) };
                for (int y=0; y<4; y++)
                {
                    encoder.Begin(target,null,4,4);
                    encoder.Clip(0,y,4,1);
                    if (y==1) encoder.Proxy(shaders,pipeline,vertices,0,0,6,bindings[0],mask,null);
                    else encoder.Draw(shaders.PreparePipeline(pipeline),vertices,0,0,6,false,bindings,default,snapshot);
                }
            }
            finally { encoder.End(); }

            copy = Check(SDL_BeginGPUCopyPass(command));
            GPUTextureRegion entire = new() { texture = target, w = 4, h = 4, d = 1 };
            GPUTextureTransferInfo output = new() { transfer_buffer = download, pixels_per_row = 4, rows_per_layer = 4 };
            SDL_DownloadFromGPUTexture(copy, &entire, &output);
            SDL_EndGPUCopyPass(copy);
            if (!FrameSubmission.Finish(ref command,false,false,true,out var handle) || command!=0)
                throw new Exception("Tracked submission did not consume the command");
            nint fence = Own(handle, SDL_ReleaseGPUFence);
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

    internal static void RunProjective(nint device, ProxyShaders shaders)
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
            attachments.Ensure(4, 4, 2);
            nint source = attachments[0].Handle;
            nint sampler = attachments[0].Sampler;
            nint target = attachments[1].Handle;
            // 在起始处预留 32 字节偏移，同时验证 vertexOffset 与非单位齐次 W 投影（W=2 时源 160..320 投影回右半幅）。
            GPUBufferCreateInfo buffer = new() { usage = 1, size = 7 * 32 };
            nint vertices = Own(SDL_CreateGPUBuffer(device, &buffer), SDL_ReleaseGPUBuffer);
            GPUTransferBufferCreateInfo transfer = new() { size = buffer.size };
            nint upload = Own(SDL_CreateGPUTransferBuffer(device, &transfer), SDL_ReleaseGPUTransferBuffer);
            transfer.size = 4 * 4 * 4;
            transfer.usage = 1;
            nint download = Own(SDL_CreateGPUTransferBuffer(device, &transfer), SDL_ReleaseGPUTransferBuffer);

            float* data = (float*)Check(SDL_MapGPUTransferBuffer(device, upload, 0));
            for (int pad = 0; pad < 8; pad++) *data++ = 0;
            ReadOnlySpan<Vector2> positions = [new(0, 0), new(1, 0), new(0, 1), new(0, 1), new(1, 0), new(1, 1)];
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

            SDL_EndGPURenderPass(ColorPass.Begin(command, source, new(0, 1, 0, 1)));
            var encoder = new SpriteBatchEncoder(command);
            encoder.Begin(target,new(0,0,1,1),4,4);
            try
            {
                // p.x = x + 320, p.y = 2*y, w = 2 => x' = x/2 + 160 (右半屏 160..320), y' = y (0..180)。
                var proj = new ProxyProjectionUniforms(new(1, 0, 0, 320), new(0, 2, 0, 0), new(0, 0, 0, 2));
                var uniforms = new ProxyUniforms(new(0, 10, 0, 0), new(0, 10, 0, 0), default, default);
                encoder.Proxy(shaders,new(4),vertices,32,0,6,new(source,sampler),uniforms,proj);
            }
            finally { encoder.End(); }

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
                    bool rightHalf = i % 4 >= 2;
                    var px = pixels + 4 * i;
                    if (px[0] != 0 || px[1] != (rightHalf ? 255 : 0) || px[2] != (rightHalf ? 0 : 255) || px[3] != 255)
                        throw new Exception($"齐次透视像素 {i} 实际 RGBA({px[0]}, {px[1]}, {px[2]}, {px[3]})");
                }
            }
            finally { SDL_UnmapGPUTransferBuffer(device, download); }

            // 非恒定 W（M14 != 0, M24 != 0）透视正确 UV 插值：target 左半蓝、右半绿，在 w=1+2x/320+y/180 下 u=0.5 移至 x'=240 (第 3 列起才是绿)。
            command = Check(SDL_AcquireGPUCommandBuffer(device));
            nint perspPass = ColorPass.Begin(command, source, new(0, 0, 0, 1));
            try
            {
                var nonUniformProj = new ProxyProjectionUniforms(
                    new(3, 0, 0, 0),
                    new(0, 2, 0, 0),
                    new(2f / 320f, 1f / 180f, 0, 1));
                var uniforms = new ProxyUniforms(new(0, 10, 0, 0), new(0, 10, 0, 0), default, default);
                shaders.DrawProjective(command, perspPass, new ProxyPipelineDescription(4), vertices, target, sampler,
                    nonUniformProj, uniforms, 0, 6, vertexOffset: 32);
            }
            finally { SDL_EndGPURenderPass(perspPass); }
            copy = Check(SDL_BeginGPUCopyPass(command));
            GPUTextureRegion srcRegion = new() { texture = source, w = 4, h = 4, d = 1 };
            SDL_DownloadFromGPUTexture(copy, &srcRegion, &output);
            SDL_EndGPUCopyPass(copy);
            submitted = command;
            command = 0;
            nint fence2 = Own(SDL_SubmitGPUCommandBufferAndAcquireFence(submitted), SDL_ReleaseGPUFence);
            if (SDL_WaitForGPUFences(device, 1, &fence2, 1) == 0) Check(0);
            pixels = (byte*)Check(SDL_MapGPUTransferBuffer(device, download, 0));
            try
            {
                // Row 0 (y'=22.5): x'(160)=240 => col 0,1,2 are BLUE, col 3 is GREEN!
                // If UV interpolation were affine (broken), col 2 would be GREEN.
                for (int col = 0; col < 4; col++)
                {
                    var px = pixels + 4 * col;
                    bool expectGreen = col == 3;
                    if (px[0] != 0 || px[1] != (expectGreen ? 255 : 0) || px[2] != (expectGreen ? 0 : 255) || px[3] != 255)
                        throw new Exception($"非均匀 W 透视 UV 插值错误 col={col}: RGBA({px[0]}, {px[1]}, {px[2]}, {px[3]})");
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
