using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace KenomaGMK.Graphics.Scene;

/// <summary>Writes scalar or vector parameters into a native-order std140 draw block.
/// Each array element starts on a vec4 boundary. Unspecified lanes keep their
/// existing values; float and integer uniforms have different bit encodings.</summary>
public static class UniformBlock
{
    public static void Write<T>(Span<byte> block, int byteOffset, int components, int elements,
        bool integer, ReadOnlySpan<T> values) where T : IFloatingPointIeee754<T>
    {
        if ((uint)(components - 1) >= 4 || elements < 1 || (byteOffset & 3) != 0)
            throw new ArgumentException("Invalid uniform layout.");
        var words = MemoryMarshal.Cast<byte,int>(block.Slice(byteOffset,
            checked((elements - 1) * 16 + components * 4)));
        int count = Math.Min(values.Length, checked(elements * components));
        for (int i = 0; i < count; ++i)
        {
            float value = float.CreateTruncating(values[i]);
            words[(i / components) * 4 + i % components] =
                integer ? (int)value : BitConverter.SingleToInt32Bits(value);
        }
    }
}
