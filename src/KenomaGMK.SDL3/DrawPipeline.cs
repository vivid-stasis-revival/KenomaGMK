using System;
using System.Runtime.InteropServices;
using KenomaGMK.Graphics;
using static KenomaGMK.SDL3.PipelineTypes;

namespace KenomaGMK.SDL3;

/// <summary>Creates a single-color triangle pipeline. The calling cache owns the returned handle.</summary>
public static unsafe class DrawPipeline
{
    public static nint Create(nint device,nint vertex,nint fragment,VertexLayout layout,uint stride,
        uint format,SurfaceBlend blend,bool depthClip)
    {
        bool instanceLayout=layout==VertexLayout.InstanceQuads, procedural=layout==VertexLayout.Procedural;
        if(device==0||vertex==0||fragment==0||format==0)throw new ArgumentException("Invalid graphics pipeline resources.");
        if(!procedural && stride<(instanceLayout?64:layout==VertexLayout.ClippedSprite?48:32))throw new ArgumentOutOfRangeException(nameof(stride));
        GPUVertexBufferDescription buffer = new() { pitch = stride, input_rate = instanceLayout ? 1u : 0u };
        GPUVertexAttribute* attrs = stackalloc GPUVertexAttribute[4];
        uint count;
        if (instanceLayout)
        {
            count = 4;
            for (uint i = 0; i < count; i++)
                attrs[i] = new() { location = i, format = 12, offset = i * 16 }; // FLOAT4
        }
        else
        {
            count = layout==VertexLayout.ClippedSprite ? 4u : 3u;
            if(count==4)attrs[3]=new(){location=3,format=12,offset=32};
            attrs[0] = new() { location = 0, format = 10 }; // FLOAT2
            attrs[1] = new() { location = 1, format = 10, offset = 8 };
            attrs[2] = new() { location = 2, format = 12, offset = 16 }; // FLOAT4
        }
        static BlendFactor AlphaFactor(BlendFactor factor) => factor switch
        {
            BlendFactor.SourceColor => BlendFactor.SourceAlpha,
            BlendFactor.InverseSourceColor => BlendFactor.InverseSourceAlpha,
            BlendFactor.DestinationColor => BlendFactor.DestinationAlpha,
            BlendFactor.InverseDestinationColor => BlendFactor.InverseDestinationAlpha,
            BlendFactor.SourceAlphaSaturate => BlendFactor.One,
            _ => factor
        };
        GPUColorTargetDescription color = new()
        {
            format = format,
            blend_state = new()
            {
                enable_blend = blend.Enabled ? (byte)1 : (byte)0,
                color_blend_op = (uint)blend.Equation, alpha_blend_op = blend.MatchAlpha ? (uint)blend.Equation : 1,
                src_color_blendfactor = (uint)blend.Source,
                dst_color_blendfactor = (uint)blend.Destination,
                src_alpha_blendfactor = (uint)(blend.MatchAlpha ? AlphaFactor(blend.Source) : BlendFactor.One),
                dst_alpha_blendfactor = (uint)(blend.MatchAlpha ? AlphaFactor(blend.Destination) : BlendFactor.InverseSourceAlpha)
            }
        };
        GPUGraphicsPipelineCreateInfo info = new()
        {
            vertex_shader = vertex, fragment_shader = fragment,
            rasterizer_state = new() { enable_depth_clip = depthClip ? (byte)1 : (byte)0 },
            vertex_input_state = new()
            {
                vertex_buffer_descriptions = procedural ? 0 : (nint)(&buffer), num_vertex_buffers = procedural ? 0u : 1u,
                vertex_attributes = procedural ? 0 : (nint)attrs, num_vertex_attributes = procedural ? 0u : count
            },
            target_info = new() { color_target_descriptions = (nint)(&color), num_color_targets = 1 }
        };
        var pipeline = SDL_CreateGPUGraphicsPipeline(device, &info);
        if (pipeline == 0) throw new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));
        return pipeline;
    }
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUGraphicsPipeline(nint device,GPUGraphicsPipelineCreateInfo* info);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();
}
