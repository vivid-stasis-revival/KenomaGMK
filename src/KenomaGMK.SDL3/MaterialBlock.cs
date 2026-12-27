using System;
using KenomaGMK.Graphics.Scene;

namespace KenomaGMK.SDL3;

/// <summary>Bind reflected byte offsets identically for live compilation and portable shader packs.
/// Unspecified fields retain any preloaded per-stage values. Callers own the snapshot lifetime.</summary>
public static class MaterialBlock
{
    public static void Write<T>(ReadOnlySpan<ShaderUniform> fields, Span<byte> block, NativeShaderPass pass,
        MaterialInputs<T> inputs, RenderPipeline.Extent source, double seconds, bool premultiplied)
    {
        foreach (var field in fields)
        {
            var value = MaterialLayout.ResolveUniform(field.Name, pass, seconds, source, inputs.Extents, premultiplied);
            if (value != null)
                UniformBlock.Write<double>(block, field.Offset, value.Length, 1, field.Type is "int" or "bool", value);
        }
    }
}
