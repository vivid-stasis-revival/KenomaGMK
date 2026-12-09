using System;
using System.Runtime.InteropServices;
using System.Text;

namespace KenomaGMK.SDL3;

/// <summary>Creates a shader on a borrowed device. The calling cache owns the returned handle.</summary>
public static unsafe class ShaderStage
{
    public static nint Create(nint device, ReadOnlySpan<byte> code, string entryPoint, uint format,
        uint stage, uint samplerCount, uint uniformBuffers, string label)
    {
        var name = Encoding.UTF8.GetBytes(entryPoint + "\0");
        fixed (byte* data = code, entry = name)
        {
            var info = new ShaderInfo { Length = (nuint)code.Length, Code = data, Entry = entry,
                Format = format, Stage = stage, Samplers = samplerCount, Uniforms = uniformBuffers };
            var result = SDL_CreateGPUShader(device, &info);
            return result != 0 ? result : throw new InvalidOperationException(label + ": " +
                Marshal.PtrToStringUTF8(SDL_GetError()));
        }
    }
    // SDL_GPUShaderCreateInfo 采用 C ABI 的顺序布局；properties 必须清零。
    [StructLayout(LayoutKind.Sequential)]
    private struct ShaderInfo
    {
        internal nuint Length;
        internal byte* Code;
        internal byte* Entry;
        internal uint Format, Stage, Samplers, StorageTextures, StorageBuffers, Uniforms, Properties;
    }

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUShader(nint device, ShaderInfo* info);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();
}
