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
            SDL_BindGPUGraphicsPipeline(pass,pipeline);
            if(!textures.IsEmpty)
                fixed(Binding* ptr=textures)SDL_BindGPUFragmentSamplers(pass,0,ptr,(uint)textures.Length);
            if(!fragment.IsEmpty)
                fixed(byte* ptr=fragment)SDL_PushGPUFragmentUniformData(command,0,ptr,(uint)fragment.Length);
            FullscreenQuad.Draw(pass);
        }
        finally { SDL_EndGPURenderPass(pass); }
    }
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_BindGPUGraphicsPipeline(nint pass,nint pipeline);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_BindGPUFragmentSamplers(nint pass,uint first,Binding* bindings,uint count);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_PushGPUFragmentUniformData(nint command,uint slot,void* data,uint size);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_EndGPURenderPass(nint pass);
}
