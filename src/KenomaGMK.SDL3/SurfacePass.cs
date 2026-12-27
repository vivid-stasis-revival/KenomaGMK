using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

/// <summary>A full-surface material draw on an existing command buffer. Capture/load policy
/// and pipeline state are supplied by the frame graph. Resource handles remain borrowed.</summary>
public static unsafe class SurfacePass
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly record struct Binding(nint Texture,nint Sampler);

    public static void Encode(nint command,nint output,nint pipeline,Vector4? clear,bool cycle,
        ReadOnlySpan<Binding> textures,ReadOnlySpan<byte> fragment)
    {
        if(command==0 || output==0 || pipeline==0)throw new ArgumentException("Missing surface pass resource.");
        foreach(var binding in textures)
            if(binding.Texture==output || binding.Texture==0 || binding.Sampler==0)
                throw new ArgumentException("Invalid sampled image or render-target feedback.");
        nint pass=ColorPass.Begin(command,output,clear,cycle);
        try
        {
            Bind(command,pass,pipeline,textures,fragment);
            FullscreenQuad.Draw(pass);
        }
        finally { SDL_EndGPURenderPass(pass); }
    }
    /// <summary>Apply a material only to the authored quad. Shares UV interpolation
    /// with ordinary sprites and preserves all pixels outside the quad.</summary>
    public static void Sprite(nint command,nint pass,nint pipeline,nint buffer,uint first,
        ReadOnlySpan<Binding> textures,ReadOnlySpan<byte> fragment)
    {
        if (command==0 || pass==0 || pipeline==0 || buffer==0)
            throw new ArgumentException("Missing sprite material resource.");
        Bind(command,pass,pipeline,textures,fragment);
        var binding=new PipelineTypes.GPUBufferBinding { buffer=buffer };
        SDL_BindGPUVertexBuffers(pass,0,&binding,1);
        SDL_DrawGPUPrimitives(pass,6,1,first,0);
    }

    static void Bind(nint command,nint pass,nint pipeline,ReadOnlySpan<Binding> textures,ReadOnlySpan<byte> fragment)
    {
        SDL_BindGPUGraphicsPipeline(pass,pipeline);
        if(!textures.IsEmpty)
            fixed(Binding* ptr=textures)SDL_BindGPUFragmentSamplers(pass,0,ptr,(uint)textures.Length);
        if(!fragment.IsEmpty)
            fixed(byte* ptr=fragment)SDL_PushGPUFragmentUniformData(command,0,ptr,(uint)fragment.Length);
    }

    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_BindGPUVertexBuffers(nint pass,uint first,PipelineTypes.GPUBufferBinding* bindings,uint count);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_DrawGPUPrimitives(nint pass,uint count,uint instances,uint first,uint firstInstance);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_BindGPUGraphicsPipeline(nint pass,nint pipeline);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_BindGPUFragmentSamplers(nint pass,uint first,Binding* bindings,uint count);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_PushGPUFragmentUniformData(nint command,uint slot,void* data,uint size);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_EndGPURenderPass(nint pass);
}
