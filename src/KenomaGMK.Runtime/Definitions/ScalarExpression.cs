namespace KenomaGMK.Runtime.Definitions;

/// <summary>
/// 有界标量表达式：常量 + 时间/拍数项 + mod + 包参数，再应用波形、缩放和乘法。
/// 不执行脚本或反射；引用关系会在加载时检查，避免 mod 别名/逐帧函数循环递归。
/// </summary>
public class ScalarExpression
{
    /// <summary>波形变换前累加的常量项。</summary>
    public double Constant { get; set; }
    /// <summary>偏移后的歌曲秒数对应的系数。</summary>
    public double TimeScale { get; set; }
    /// <summary>求值前加到歌曲时刻的秒数，也影响拍数与轨道查询。</summary>
    public double TimeOffset { get; set; }
    /// <summary>BPM 映射所得拍数对应的系数。</summary>
    public double BeatScale { get; set; }
    /// <summary>按声明顺序累加到输入的 mod 名称。</summary>
    public string[] Mods { get; set; } = [];
    /// <summary>要累加的资源包数值参数名，null 时跳过。</summary>
    public string? Parameter { get; set; }
    /// <summary>传给原生配置的分量索引，默认 -1。</summary>
    public int ParameterIndex { get; set; } = -1;
    /// <summary>对累加值应用 sin 或 cos，未指定时直接使用累加值。</summary>
    public string? Wave { get; set; }
    /// <summary>按同一时刻的指定 mod 值缩放，可省略。</summary>
    public string? MultiplyMod { get; set; }
    /// <summary>在单个 MultiplyMod 后依次相乘的轨道名。</summary>
    public string[] MultiplyMods { get; set; } = [];
    /// <summary>取整后应用的可选下限。</summary>
    public double? Minimum { get; set; }
    /// <summary>下限处理后应用的可选上限。</summary>
    public double? Maximum { get; set; }
    /// <summary>是否乘以已加 TimeOffset 的歌曲秒数。</summary>
    public bool MultiplyTime { get; set; }
    /// <summary>波形变换后应用的倍率，默认 1。</summary>
    public double Scale { get; set; } = 1;
    /// <summary>按难度指定的额外倍率，未命中时为 1。</summary>
    public Dictionary<string, double>? DifficultyScale { get; set; }
    /// <summary>可选的最终取余周期。</summary>
    public double? Wrap { get; set; }
    /// <summary>是否在所有乘法之后、限幅与取余之前向下取整。</summary>
    public bool Floor { get; set; }
    /// <summary>加载时要求资源参数严格大于此值，null 表示没有此约束。</summary>
    public double? ParameterMinimumExclusive { get; set; }
    /// <summary>读取轨道及可选资源包参数。轨道的求值时刻由调用方在绑定上下文时确定。</summary>
    public interface IInputs
    {
        /// <summary>读取当前采样时刻的轨道值。</summary>
        double Mod(string name);
        /// <summary>读取声明中的资源包参数与分量。</summary>
        double Resource(string name, int component);
    }

    /// <summary>按声明顺序累加各项，然后执行波形、缩放、乘法、向下取整、限幅及取余。
    /// seconds 为已加 TimeOffset 的秒数，beat 为对应拍数。两个倍率按顺序乘，以保留源格式的精度。</summary>
    public double Sample<T>(double seconds, double beat, T inputs, double scale, double difficultyScale)
        where T : IInputs
    {
        double value = Constant + TimeScale * seconds + BeatScale * beat;
        foreach (string name in Mods) value += inputs.Mod(name);
        if (Parameter != null) value += inputs.Resource(Parameter, ParameterIndex);
        value = Wave switch { "sin" => Math.Sin(value), "cos" => Math.Cos(value), _ => value };
        value *= scale;
        value *= difficultyScale;
        if (MultiplyMod != null) value *= inputs.Mod(MultiplyMod);
        foreach (string name in MultiplyMods) value *= inputs.Mod(name);
        if (MultiplyTime) value *= seconds;
        if (Floor) value = Math.Floor(value);
        if (Minimum is {} min) value = Math.Max(min, value);
        if (Maximum is {} max) value = Math.Min(max, value);
        return Wrap is {} period ? value % period : value;
    }
}
