namespace KenomaGMK.Core;

/// <summary>单个音符帧的图集区域及原点；数据坐标与逻辑显示尺寸保持分离。</summary>
public sealed class NoteSkinFrame
{
    public required string Key { get; init; }
    public required string File { get; init; }
    public required float LocalX { get; init; }
    public required float LocalY { get; init; }
    public required float Width { get; init; }
    public required float Height { get; init; }
    public string? SourceSprite { get; init; }
    public int SourceFrame { get; init; }
    public int? ExpectedTextureWidth { get; init; }
    public int? ExpectedTextureHeight { get; init; }
    public float UvX { get; init; } = 0;
    public float UvY { get; init; } = 0;
    public float UvW { get; init; } = 1;
    public float UvH { get; init; } = 1;
}
