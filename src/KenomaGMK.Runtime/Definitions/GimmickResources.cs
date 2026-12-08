namespace KenomaGMK.Runtime.Definitions;

/// <summary>精灵源帧尺寸与原点；Frames 为空时兼容仅提供 FrameCount 的图集 catalog 模式。</summary>
public sealed class GimmickSprite
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int OriginX { get; set; }
    public int OriginY { get; set; }
    public string? Scope { get; set; }
    public bool Lazy { get; set; }
    public List<string> Frames { get; set; } = [];
    public int? FrameCount { get; set; }
    public int EffectiveFrameCount => Frames.Count > 0 ? Frames.Count : FrameCount ?? 0;
}

/// <summary>可选的资源尺寸与帧数契约；全零表示来自简化清单的仅名称契约。</summary>
public sealed class GimmickSpriteRequirement
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int Frames { get; set; }
    public bool IsNameOnly => Width == 0 && Height == 0 && Frames == 0;
}

/// <summary>资源候选位置，Scope 限 pack / definition / shared。</summary>
public sealed class GimmickResourceLocation
{
    public string Scope { get; set; } = "pack";
    public string Path { get; set; } = "";
}

/// <summary>把包内纹理参数解析为文件或别名。</summary>
public sealed class GimmickTextureSource
{
    public string? Parameter { get; set; }
    public List<GimmickResourceLocation> Candidates { get; set; } = [];
    public Dictionary<string, List<GimmickResourceLocation>> Aliases { get; set; } = [];
}
