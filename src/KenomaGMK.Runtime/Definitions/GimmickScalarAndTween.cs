using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>时间轴标量绑定表达式：支持 mod 读取、可选资源包参数及平滑采样。</summary>
public class GimmickScalar : ScalarExpression
{
    readonly record struct CallbackInputs(Func<string, double> ReadMod, Func<string, int, double>? ReadResource) : IInputs
    {
        public double Mod(string name) => ReadMod(name);
        public double Resource(string name, int component) => ReadResource != null
            ? ReadResource(name, component)
            : throw new InvalidDataException("No resource parameters are loaded.");
    }

    public double Evaluate(double time, double beat, Func<string, double> mod, string difficulty = "",
        Func<string, int, double>? resource = null)
    {
        double seconds = time + TimeOffset;
        // start_song keeps force_chart verbatim. Draw_74 tests the three ordinary
        // names literally; the source compiler stores the initial value as ENCORE.
        // A partial (custom) binding still uses unit scale for unknown keys.
        double diffScale = 1;
        if (DifficultyScale is { } scales && !scales.TryGetValue(difficulty, out diffScale))
            diffScale = scales.ContainsKey("OPENING") && scales.ContainsKey("MIDDLE") && scales.ContainsKey("FINALE")
                ? scales.GetValueOrDefault("ENCORE", 1) : 1;
        return Sample(seconds, beat, new CallbackInputs(mod, resource), Scale, diffScale);
    }
}

/// <summary>绘制项属性缓动段（Delay/Duration 单位均为秒）。</summary>
public sealed class GimmickTween : DrawingTween;

/// <summary>以动态色相与指定饱和度、明度合成绘制颜色。</summary>
public sealed class GimmickHsvTint
{
    public GimmickScalar Hue { get; set; } = new();
    public double Saturation { get; set; } = 1;
    public double Brightness { get; set; } = 1;
}

/// <summary>闭区间时间段（单位秒，两端均包含）。</summary>
public sealed class GimmickTimeRange
{
    public double Start { get; set; }
    public double End { get; set; }
    public bool Contains(double time) => time >= Start && time <= End;
}

/// <summary>以回调序号为种子的确定性随机放置。</summary>
public sealed class GimmickRandomPlacement
{
    public uint SeedMultiplier { get; set; } = 47;
    public uint SeedOffset { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IntegerCoordinates { get; set; } = true;
    public bool RandomHue { get; set; }
}
