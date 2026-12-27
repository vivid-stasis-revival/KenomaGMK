using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Binding = KenomaGMK.SDL3.SurfacePass.Binding;

namespace KenomaGMK.SDL3;

/// <summary>Records one stream of color passes. Bindings and uniforms borrow immutable
/// batch snapshots until the end of the pass. Vertex offsets are bytes; first is a vertex index.</summary>
public unsafe ref struct SpriteBatchEncoder(nint command)
{
    [StructLayout(LayoutKind.Sequential)]
    readonly record struct Scissor(int X,int Y,int Width,int Height);

    nint target, pass, pipeline, vertex;
    uint offset;
    Scissor? clip;
    ReadOnlySpan<byte> vertexData, fragmentData;
    ReadOnlySpan<Binding> textures;

    public void End()
    {
        if (pass == 0) return;
        SDL_EndGPURenderPass(pass);
        pass = target = pipeline = vertex = 0;
        clip = null;
        vertexData = fragmentData = default;
        textures = default;
    }

    [StructLayout(LayoutKind.Sequential)]
    readonly record struct Viewport(float X,float Y,float W,float H,float MinDepth,float MaxDepth);

    public void Begin(nint output, Vector4? clear, int width, int height, bool force = false)
    {
        if (!force && pass != 0 && output == target && !clear.HasValue) return;
        End();
        pass = ColorPass.Begin(command, output, clear);
        target = output;
        var viewport = new Viewport(0,0,width,height,0,1);
        SDL_SetGPUViewport(pass, &viewport);
    }

    public void Surface(nint output, nint program, Vector4? clear,
        ReadOnlySpan<Binding> sampled, ReadOnlySpan<byte> uniforms)
    {
        End();
        SurfacePass.Encode(command, output, program, clear, false, sampled, uniforms);
    }

    public void Clip(int x, int y, int width, int height)
    {
        var next = new Scissor(x,y,width,height);
        if (clip == next) return;
        SDL_SetGPUScissor(pass, &next);
        clip = next;
    }

    void Bind(nint program, nint buffer, uint byteOffset)
    {
        if (pass == 0 || program == 0 || buffer == 0) throw new InvalidOperationException("Missing GPU draw resource.");
        if (pipeline != program)
        {
            SDL_BindGPUGraphicsPipeline(pass, program);
            pipeline = program;
            textures = default;
            vertexData = fragmentData = default;
        }
        if (vertex == buffer && offset == byteOffset) return;
        var vb = new PipelineTypes.GPUBufferBinding { buffer=buffer, offset=byteOffset };
        SDL_BindGPUVertexBuffers(pass, 0, &vb, 1);
        vertex = buffer;
        offset = byteOffset;
    }

    public void Draw(nint program, nint buffer, uint byteOffset, uint first, uint count,
        bool instanced, ReadOnlySpan<Binding> sampled, ReadOnlySpan<byte> vs, ReadOnlySpan<byte> fs)
    {
        Bind(program, buffer, byteOffset);
        if (!vs.IsEmpty && !vs.SequenceEqual(vertexData))
            fixed (byte* p = vs) SDL_PushGPUVertexUniformData(command,0,p,(uint)vs.Length);
        if (!fs.IsEmpty && !fs.SequenceEqual(fragmentData))
            fixed (byte* p = fs) SDL_PushGPUFragmentUniformData(command,0,p,(uint)fs.Length);
        if (!sampled.IsEmpty && !sampled.SequenceEqual(textures))
            fixed (Binding* p = sampled) SDL_BindGPUFragmentSamplers(pass,0,p,(uint)sampled.Length);
        vertexData = vs;
        fragmentData = fs;
        textures = sampled;
        SDL_DrawGPUPrimitives(pass,instanced ? 6u : count,instanced ? count : 1u,first,0);
    }

    public void Proxy(ProxyShaders programs, ProxyPipelineDescription desc, nint buffer, uint byteOffset,
        uint first, uint count, Binding image, scoped in ProxyUniforms uniforms, ProxyProjectionUniforms? projection)
    {
        Bind(projection.HasValue ? programs.PrepareProjectivePipeline(desc) : programs.PreparePipeline(desc), buffer, byteOffset);
        SDL_BindGPUFragmentSamplers(pass,0,&image,1);
        // The proxy uniforms and image are transient values, not borrowed array snapshots.
        textures = default;
        vertexData = fragmentData = default;
        if (projection is {} matrix) ProxyShaders.DrawProjectiveBound(command,pass,matrix,uniforms,first,count);
        else ProxyShaders.DrawBound(command,pass,uniforms,first,count);
    }

    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_SetGPUViewport(nint pass,Viewport* viewport);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_SetGPUScissor(nint pass,Scissor* rect);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_BindGPUVertexBuffers(nint pass,uint first,PipelineTypes.GPUBufferBinding* bindings,uint count);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_DrawGPUPrimitives(nint pass,uint count,uint instances,uint first,uint firstInstance);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_BindGPUGraphicsPipeline(nint pass,nint pipeline);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_BindGPUFragmentSamplers(nint pass,uint first,Binding* bindings,uint count);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_PushGPUVertexUniformData(nint command,uint slot,void* data,uint size);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_PushGPUFragmentUniformData(nint command,uint slot,void* data,uint size);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_EndGPURenderPass(nint pass);
}

/// <summary>Consume a submission once even on failure. SDL forbids cancelling a command
/// after acquiring a swapchain image; in that case the cleanup path must still submit it.</summary>
public static class FrameSubmission
{
    public static bool Finish(ref nint command, bool acquired, bool abort, bool tracked, out nint fence)
    {
        nint cmd = command;
        command = fence = 0;
        if (cmd == 0) return true;
        if (abort && !acquired) return SDL_CancelGPUCommandBuffer(cmd) != 0;
        if (!tracked) return SDL_SubmitGPUCommandBuffer(cmd) != 0;
        fence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
        return fence != 0;
    }

    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern byte SDL_CancelGPUCommandBuffer(nint command);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern byte SDL_SubmitGPUCommandBuffer(nint command);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern nint SDL_SubmitGPUCommandBufferAndAcquireFence(nint command);
}
