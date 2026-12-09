using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

/// <summary>Open a color-only SDL pass on a borrowed command buffer. A null clear
/// color loads the previous contents. The caller must end the pass before switching targets.</summary>
public static unsafe class ColorPass
{
    public static nint Begin(nint command, nint target, Vector4? clear, bool cycle = false)
    {
        Attachment info = new() { Texture = target, Color = clear.GetValueOrDefault(),
            Load = clear.HasValue ? 1u : 0u, Cycle = cycle ? (byte)1 : (byte)0 };
        nint pass = SDL_BeginGPURenderPass(command, &info, 1, 0);
        return pass != 0 ? pass : throw new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Attachment
    {
        internal nint Texture;
        internal uint Level, Layer;
        internal Vector4 Color;
        internal uint Load, Store;
        internal nint ResolveTexture;
        internal uint ResolveLevel, ResolveLayer;
        internal byte Cycle, CycleResolve, Padding1, Padding2;
    }

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    static extern nint SDL_BeginGPURenderPass(nint command, Attachment* targets, uint count, nint depth);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    static extern nint SDL_GetError();
}
