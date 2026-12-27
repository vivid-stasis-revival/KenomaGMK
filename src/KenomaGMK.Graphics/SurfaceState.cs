#nullable enable
namespace KenomaGMK.Graphics;

public enum VertexLayout { Procedural, Sprite, ClippedSprite, InstanceQuads }

public enum BlendEquation : uint { Add = 1, DestinationMinusSource = 3, Minimum = 4 }

/// <summary>Ordinary host draws use separate coverage alpha. GM surfaces apply the RGB equation to alpha too.</summary>
public readonly record struct SurfaceBlend(bool Enabled,BlendFactor Source,BlendFactor Destination)
{
    public BlendEquation Equation { get; init; } = BlendEquation.Add;
    public bool MatchAlpha { get; init; }

    public static SurfaceBlend FromVsp(string? mode, string? source = null, string? destination = null)
    {
        static BlendFactor? Factor(string? token) => (token?.StartsWith("bm_", System.StringComparison.Ordinal) == true ? token[3..] : token) switch
        {
            "zero" => BlendFactor.Zero, "one" => BlendFactor.One,
            "src_color" => BlendFactor.SourceColor, "inv_src_color" => BlendFactor.InverseSourceColor,
            "dest_color" => BlendFactor.DestinationColor, "inv_dest_color" => BlendFactor.InverseDestinationColor,
            "src_alpha" => BlendFactor.SourceAlpha, "inv_src_alpha" => BlendFactor.InverseSourceAlpha,
            "dest_alpha" => BlendFactor.DestinationAlpha, "inv_dest_alpha" => BlendFactor.InverseDestinationAlpha,
            "src_alpha_sat" => BlendFactor.SourceAlphaSaturate, _ => null
        };
        SurfaceBlend blend = mode switch
        {
            "add" => new(true, BlendFactor.SourceAlpha, BlendFactor.One),
            "multiply" => Multiply,
            "inv" => InverseZero,
            "screen" => new(true, BlendFactor.InverseDestinationColor, BlendFactor.One),
            "max" => new(true, BlendFactor.SourceAlpha, BlendFactor.InverseSourceColor),
            "min" => new(true, BlendFactor.One, BlendFactor.One) { Equation = BlendEquation.Minimum },
            "subtract" => new(true, BlendFactor.SourceAlpha, BlendFactor.One) { Equation = BlendEquation.DestinationMinusSource },
            "custom" when Factor(source) is { } src && Factor(destination) is { } dst => new(true, src, dst),
            _ => Alpha
        };
        return blend with { MatchAlpha = true };
    }

    public static SurfaceBlend Replace => new(false,BlendFactor.One,BlendFactor.Zero);
    public static SurfaceBlend Alpha => new(true,BlendFactor.SourceAlpha,BlendFactor.InverseSourceAlpha);
    public static SurfaceBlend Premultiplied => new(true,BlendFactor.One,BlendFactor.InverseSourceAlpha);
    public static SurfaceBlend Multiply => new(true,BlendFactor.DestinationColor,BlendFactor.Zero);
    public static SurfaceBlend Inverse => new(true,BlendFactor.InverseDestinationColor,BlendFactor.InverseSourceColor);
    public static SurfaceBlend InverseZero => new(true,BlendFactor.InverseDestinationColor,BlendFactor.Zero);
}
