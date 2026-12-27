using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using static KenomaGMK.Graphics.Scene.RenderPipeline;

namespace KenomaGMK.SDL3;

/// <summary>Common SDL vertex ABI: position.xy, uv.xy, rgba. Buffer ownership, fences,
/// and the optional instanced streams interspersed in the upload stay with the caller.</summary>
public static class SpriteStream
{
    public const int Stride = 32;
    public static ProxyPipelineDescription Pipeline(uint format, SurfaceBlend blend) =>
        new(format, Stride, blend.Source, blend.Destination)
        { Equation = blend.Equation, MatchAlpha = blend.MatchAlpha };

    public static ImageQuad Corners(Rect r, float degrees = 0)
    {
        if (degrees == 0) return new(new(r.X,r.Y),new(r.X+r.W,r.Y),new(r.X,r.Y+r.H),new(r.X+r.W,r.Y+r.H));
        var rotation = Matrix3x2.CreateRotation(degrees * MathF.PI / 180, new(r.X + r.W / 2, r.Y + r.H / 2));
        return ImageQuad.FromPixels(rotation,r.X,r.Y,r.W,r.H);
    }

    public static void Append(List<float> output, in ImageQuad q, Rect uv, Color top, Color bottom, float opacity)
    {
        int start = output.Count;
        CollectionsMarshal.SetCount(output,checked(start + 48));
        Write(MemoryMarshal.Cast<float,ProxyVertex>(CollectionsMarshal.AsSpan(output)[start..]), q, uv,
            new(top.R, top.G, top.B, top.A * opacity), new(bottom.R, bottom.G, bottom.B, bottom.A * opacity));
    }

    public static void Append(List<ProxyVertex> output, in ImageQuad q, Rect uv, Vector4 top, Vector4 bottom, bool premultiply)
    {
        static Vector4 Tint(Vector4 c) => new(c.X*c.W,c.Y*c.W,c.Z*c.W,c.W);
        int start = output.Count;
        CollectionsMarshal.SetCount(output,checked(start + 6));
        Write(CollectionsMarshal.AsSpan(output)[start..], q, uv,
            premultiply ? Tint(top) : top, premultiply ? Tint(bottom) : bottom);
    }

    static void Write(Span<ProxyVertex> dst, in ImageQuad q, Rect uv, Vector4 top, Vector4 bottom)
    {
        dst[0] = new(q.TopLeft,new(uv.X,uv.Y),top);
        dst[1] = dst[4] = new(q.TopRight,new(uv.X+uv.W,uv.Y),top);
        dst[2] = dst[3] = new(q.BottomLeft,new(uv.X,uv.Y+uv.H),bottom);
        dst[5] = new(q.BottomRight,new(uv.X+uv.W,uv.Y+uv.H),bottom);
    }

    /// <summary>Complete an already mapped transfer without allocating. Hosts select
    /// cycle for a rotating transfer buffer or false for a fence-protected mesh slot.</summary>
    public static unsafe void UploadMapped<T>(nint device, nint command, nint transfer, nint buffer,
        nint mapped, Span<T> vertices, bool cycle) where T : unmanaged
    {
        if (mapped == 0) throw new ArgumentNullException(nameof(mapped));
        uint bytes;
        try
        {
            bytes = checked((uint)(vertices.Length * sizeof(T)));
            vertices.CopyTo(new Span<T>((void*)mapped, vertices.Length));
        }
        finally { SDL_UnmapGPUTransferBuffer(device, transfer); }
        if (bytes == 0) return;
        nint copy = SDL_BeginGPUCopyPass(command);
        if (copy == 0) throw new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));
        try
        {
            TransferLocation source = new() { Transfer = transfer };
            BufferRegion destination = new() { Buffer = buffer, Size = bytes };
            SDL_UploadToGPUBuffer(copy, &source, &destination, cycle ? (byte)1 : (byte)0);
        }
        finally { SDL_EndGPUCopyPass(copy); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TransferLocation { public nint Transfer; public uint Offset; }
    [StructLayout(LayoutKind.Sequential)]
    struct BufferRegion { public nint Buffer; public uint Offset, Size; }
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    static extern void SDL_UnmapGPUTransferBuffer(nint device, nint transfer);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    static extern nint SDL_BeginGPUCopyPass(nint command);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    static extern unsafe void SDL_UploadToGPUBuffer(nint pass, TransferLocation* source, BufferRegion* destination, byte cycle);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    static extern void SDL_EndGPUCopyPass(nint pass);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    static extern nint SDL_GetError();
}
