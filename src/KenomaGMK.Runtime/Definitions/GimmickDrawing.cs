using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>一个 shader pass 的绑定：uniforms 每项 1..4 个标量分量，samplers 指定纹理与过滤/寻址方式。</summary>
public sealed class GimmickShaderMode
{
    public string Shader { get; set; } = "";
    public Dictionary<string, GimmickScalar[]> Uniforms { get; set; } = [];
    public Dictionary<string, string> Samplers { get; set; } = [];
    // Resolved sampler IDs are session-local. Keep the sprite declaration intact for drawing and export.
    internal Dictionary<string, string>? ResolvedSamplers { get; set; }
    public string[] LinearSamplers { get; set; } = [];
    public string[] ClampSamplers { get; set; } = [];
}

/// <summary>对象背景层：先在 320×180 离屏目标绘制 Drawing，再可选过 Effect。</summary>
public sealed class GimmickBackground
{
    public GimmickDrawing Drawing { get; set; } = new();
    public GimmickShaderMode? Effect { get; set; }
}

/// <summary>回调或静态覆盖层绘制声明。</summary>
public sealed class GimmickDrawing
{
    public string Sprite { get; set; } = "";
    public GimmickHsvTint? HsvTint { get; set; }
    public GimmickLifecycleDefinition? Lifecycle { get; set; }
    public string Stage { get; set; } = GimmickStages.Gui;
    public string? AlphaMod { get; set; }
    public bool NotesOnly { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double ScaleX { get; set; } = 1;
    public double ScaleY { get; set; } = 1;
    public double Alpha { get; set; } = 1;
    public double MinimumAlpha { get; set; }
    public double MinimumAbsScale { get; set; }
    public double Angle { get; set; }
    public double VelocityX { get; set; }
    public double VelocityY { get; set; }
    public int Frame { get; set; }
    public string? FrameMod { get; set; }
    public Dictionary<string, GimmickScalar> Bindings { get; set; } = [];
    public uint ColorBgr { get; set; } = 0xFFFFFF;
    public double FramesPerSecond { get; set; }
    public int Depth { get; set; }
    public int SortOrder { get; set; }
    public double Lifetime { get; set; } = 1;
    public double? EventValue { get; set; }
    public bool LatestOnly { get; set; }
    public List<GimmickTimeRange> SuppressRanges { get; set; } = [];
    public GimmickRandomPlacement? Random { get; set; }
    public List<GimmickTween> Tweens { get; set; } = [];

    /// <summary>按回调年龄及缓动表计算基础属性或显式缓动值。</summary>
    public double Value(string property, double age)
    {
        double value = property switch
        {
            "x" => X + VelocityX * age,
            "y" => Y + VelocityY * age,
            "scaleX" => ScaleX,
            "scaleY" => ScaleY,
            "angle" => Angle,
            _ => Alpha
        };
        return DrawingTween.Value(Tweens, property, age, value, Easings.Eval);
    }

    /// <summary>优先计算时间轴标量绑定，未绑定时按回调年龄求值。</summary>
    public double Value(string property, double age, Func<string, double> mod, double time, double beat,
        string difficulty = "", Func<string, int, double>? resource = null) =>
        Bindings.TryGetValue(property, out var scalar)
            ? scalar.Evaluate(time, beat, mod, difficulty, resource)
            : Value(property, age);
}

/// <summary>按深度从大到小合成的房间背景或效果层。</summary>
public sealed class GimmickRoomLayer
{
    public string Name { get; set; } = "";
    public List<GimmickDrawing> Drawings { get; set; } = [];
    public string? FrameSelectionEvent { get; set; }
    public uint FrameSelectionSeed { get; set; }
    public string? Sprite { get; set; }
    public int Depth { get; set; }
    public string? AlphaMod { get; set; }
    public string? VisibleMod { get; set; }
    public string? FrameMod { get; set; }
    public double FramesPerSecond { get; set; }
    public string? FrameSpeedMod { get; set; }
    public GimmickShaderMode? Effect { get; set; }
    public bool FilterOnly { get; set; }
    public Dictionary<string, GimmickScalar> Bindings { get; set; } = [];
    public double Alpha { get; set; } = 1;
    public uint ColorBgr { get; set; } = 0xFFFFFF;
    public bool Stretch { get; set; }
    public bool TileVertical { get; set; }
    public double ScrollY { get; set; }
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double ScrollX { get; set; }
    public bool TileHorizontal { get; set; }
    public bool Visible { get; set; } = true;
}

/// <summary>区域粒子发射器配置（60 Hz 逻辑 tick 基准）。</summary>
public sealed class GimmickParticleEmitter
{
    public string Sprite { get; set; } = "";
    public string IntervalMod { get; set; } = "";
    public string? SaturationMod { get; set; }
    public double Width { get; set; } = 320;
    public double Height { get; set; } = 180;
    public int ParticlesPerEmission { get; set; } = 2;
    public double Speed { get; set; } = 1.5;
    public double Lifetime { get; set; } = 2;
    public double Margin { get; set; } = 50;
    public uint Seed { get; set; } = 271;
    public string? FidelityNote { get; set; }
}

/// <summary>使用游戏字体图集按离散索引绘制文本表的叠加层。</summary>
public sealed class GimmickTextOverlay
{
    public string[] Frames { get; set; } = [];
    public string? IndexMod { get; set; }
    public string? AlphaMod { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Alpha { get; set; } = 1;
    public bool Center { get; set; }
    public bool Outline { get; set; }
    public uint ColorBgr { get; set; } = 0xffffff;
    public uint? BottomColorBgr { get; set; }
    public double Scale { get; set; } = 1;
    public int Depth { get; set; }
    public int SortOrder { get; set; }
    public uint OutlineColorBgr { get; set; }
}

/// <summary>回调取值的闭区间与可选整数约束。</summary>
public sealed class GimmickCallbackConstraint
{
    public double Minimum { get; set; }
    public double Maximum { get; set; }
    public bool Integer { get; set; }

    public bool Accepts(double value) => double.IsFinite(value) && value >= Minimum && value <= Maximum && (!Integer
        || value == Math.Truncate(value));
}

/// <summary>以回调首次触发为起点推导的隐式渐变通道。</summary>
public sealed class GimmickCallbackFade
{
    public string Callback { get; set; } = "";
    public double Duration { get; set; } = 1;
    public double From { get; set; }
    public double To { get; set; } = 1;
    public string Ease { get; set; } = "linear";
    public bool RequireResourcePack { get; set; }
    public string? RequireResourceRoom { get; set; }
    public bool RestartUntilInitialCompletion { get; set; }
}
