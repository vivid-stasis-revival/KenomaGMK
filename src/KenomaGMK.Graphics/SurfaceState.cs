namespace KenomaGMK.Graphics;

public enum VertexLayout { Procedural, Sprite, ClippedSprite, InstanceQuads }

/// <summary>RGB factors for GameMaker draws; blended alpha independently uses One / InverseSourceAlpha.</summary>
public readonly record struct SurfaceBlend(bool Enabled,BlendFactor Source,BlendFactor Destination)
{
    public static SurfaceBlend Replace => new(false,BlendFactor.One,BlendFactor.Zero);
    public static SurfaceBlend Alpha => new(true,BlendFactor.SourceAlpha,BlendFactor.InverseSourceAlpha);
    public static SurfaceBlend Premultiplied => new(true,BlendFactor.One,BlendFactor.InverseSourceAlpha);
    public static SurfaceBlend Multiply => new(true,BlendFactor.DestinationColor,BlendFactor.Zero);
    public static SurfaceBlend Inverse => new(true,BlendFactor.InverseDestinationColor,BlendFactor.InverseSourceColor);
    public static SurfaceBlend InverseZero => new(true,BlendFactor.InverseDestinationColor,BlendFactor.Zero);
}
