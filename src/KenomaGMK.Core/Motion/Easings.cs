namespace KenomaGMK.Core;

/// <summary>
/// 命名曲线与二进制编号共用的数学实现。前者夹取进度，后者保留原版对区间外输入的求值。
/// </summary>
public static class Easings
{
    static readonly HashSet<string> Known = new("linear inSine outSine inOutSine inQuad outQuad inOutQuad inCubic outCubic inOutCubic inQuart outQuart inOutQuart inQuint outQuint inOutQuint inExpo outExpo inOutExpo inCirc outCirc inOutCirc inBack outBack inOutBack inElastic outElastic inOutElastic inBounce outBounce inOutBounce".Split(' '));
    /// <summary>去掉 “Ease” 前缀并做大小写无关匹配；无法识别时原样返回，让诊断能报出作者写的原拼写。</summary>
    /// <param name="s">输入的缓动名称。</param>
    /// <returns>规范化的缓动名称。</returns>
    public static string Normalize(string s)
    {
        s = s.Trim();
        if (s.StartsWith("Ease", StringComparison.OrdinalIgnoreCase))
        {
            s = s[4..];
        }
        return Known.FirstOrDefault(k => k.Equals(s, StringComparison.OrdinalIgnoreCase)) ?? s;
    }

    /// <summary>检查缓动名称是否受当前求值器支持。</summary>
    /// <param name="s">输入的缓动名称。</param>
    /// <returns>存在该缓动函数时为 true。</returns>
    public static bool IsKnown(string s) => Known.Contains(Normalize(s));
    /// <summary>求缓动值；t 先夹到 [0,1]，端点精确返回 0/1。非端点的名称未知时抛异常，由调用方转成诊断，不静默退成 linear。</summary>
    /// <param name="ease">插值使用的缓动函数名。</param>
    /// <param name="t">归一化的时间进度。</param>
    /// <returns>该进度对应的缓动系数。</returns>
    /// <exception cref="InvalidDataException">缓动名称不受支持。</exception>
    public static double Eval(string ease, double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (t is 0 or 1)
        {
            return t;
        }
        return Curve(ease, t);
    }

    /// <summary>规范化并求缓动值；未知名称回退为夹取后的线性进度，供回调淡入等宽容路径共用。</summary>
    public static double EvalOrLinear(string ease, double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (t is 0 or 1) return t;
        string normalized = Normalize(ease);
        return Known.Contains(normalized) ? Curve(normalized, t) : t;
    }

    static readonly string[] BinaryNames = "unknown linear outElastic inExpo outExpo inOutExpo inQuad outQuad inOutQuad inCubic outCubic inOutCubic outBack inSine outSine inOutSine outQuart inOutCirc inCirc outCirc".Split(' ');

    /// <summary>按 VSB 源编号排列的缓动名称，用于宿主编辑及导出。</summary>
    public static IReadOnlyList<string> BinaryCurveNames { get; } = Array.AsReadOnly(BinaryNames);

    /// <summary>返回文件中的曲线名。越界编号保留数字以便报告。</summary>
    public static string BinaryName(byte id) => id < BinaryNames.Length ? BinaryNames[id] : $"ease_{id}";

    /// <summary>将 VSM 曲线名映射到 VSB 二进制编号（0..19）；无法表示为二进制缓动时返回 null。</summary>
    public static byte? TryBinaryId(string ease)
    {
        string normalized = Normalize(ease);
        if (normalized.Length == 0) return 0;
        int index = Array.IndexOf(BinaryNames, normalized);
        return index >= 0 ? (byte)index : null;
    }

    /// <summary>求原版二进制曲线。未知编号按线性求值；游玩时的进度允许外推。</summary>
    public static double EvalBinary(int id, double t)
    {
        if (id <= 0 || id >= BinaryNames.Length) return t;
        // 指数与弹性公式在这些端点的解析值无法精确落在对应的关键帧上。
        if (t == 0 && id is 2 or 3 or 5) return 0;
        if (t == 1 && id is 2 or 4 or 5) return 1;
        return Curve(BinaryNames[id], t);
    }

    static double Curve(string ease, double t)
    {
        // back 曲线的过冲系数，inOutBack 使用相同常数再乘以 1.525。
        const double back = 1.70158;
        return ease switch
        {
            "linear" => t,
            "inSine" => 1 - Math.Cos(t * Math.PI / 2),
            "outSine" => Math.Sin(t * Math.PI / 2),
            "inOutSine" => (1 - Math.Cos(Math.PI * t)) / 2,
            "inQuad" => t * t,
            "outQuad" => 1 - Math.Pow(1 - t, 2),
            "inOutQuad" => InOut(t, 2),
            "inCubic" => t * t * t,
            "outCubic" => 1 - Math.Pow(1 - t, 3),
            "inOutCubic" => InOut(t, 3),
            "inQuart" => Math.Pow(t, 4),
            "outQuart" => 1 - Math.Pow(1 - t, 4),
            "inOutQuart" => InOut(t, 4),
            "inQuint" => Math.Pow(t, 5),
            "outQuint" => 1 - Math.Pow(1 - t, 5),
            "inOutQuint" => InOut(t, 5),
            "inExpo" => Math.Pow(2, 10 * (t - 1)),
            "outExpo" => 1 - Math.Pow(2, -10 * t),
            "inOutExpo" => t < .5 ? Math.Pow(2, 20 * t - 10) / 2 : (2 - Math.Pow(2, -20 * t + 10)) / 2,
            "inCirc" => 1 - Math.Sqrt(1 - t * t),
            "outCirc" => Math.Sqrt(1 - Math.Pow(t - 1, 2)),
            "inOutCirc" => t < .5 ? (1 - Math.Sqrt(1 - 4 * t * t)) / 2 : (Math.Sqrt(1 - Math.Pow(-2 * t + 2, 2)) + 1) / 2,
            "inBack" => (back + 1) * t * t * t - back * t * t,
            "outBack" => 1 + (back + 1) * Math.Pow(t - 1, 3) + back * Math.Pow(t - 1, 2),
            "inOutBack" => t < .5 ? Math.Pow(2 * t, 2) * ((back * 1.525 + 1) * 2 * t - back * 1.525) / 2 : (Math.Pow(2 * t - 2,
                2) * ((back * 1.525 + 1) * (t * 2 - 2) + back * 1.525) + 2) / 2,
            "inElastic" => -Math.Pow(2, 10 * t - 10) * Math.Sin((t * 10 - 10.75) * 2 * Math.PI / 3),
            "outElastic" => Math.Pow(2, -10 * t) * Math.Sin((t * 10 - .75) * 2 * Math.PI / 3) + 1,
            "inOutElastic" => t < .5 ? -(Math.Pow(2, 20 * t - 10) * Math.Sin((20 * t - 11.125) * 2 * Math.PI / 4.5)) / 2 : Math.Pow(2,
                -20 * t + 10) * Math.Sin((20 * t - 11.125) * 2 * Math.PI / 4.5) / 2 + 1,
            "outBounce" => Bounce(t),
            "inBounce" => 1 - Bounce(1 - t),
            "inOutBounce" => t < .5 ? (1 - Bounce(1 - 2 * t)) / 2 : (1 + Bounce(2 * t - 1)) / 2,
            _ => throw new InvalidDataException($"Unsupported easing: {ease}")
        };
    }

    static double InOut(double t, int power) => t < .5 ? Math.Pow(2 * t, power) / 2 : 1 - Math.Pow(2 - 2 * t, power) / 2;
    /// <summary>2.75 分段的弹跳常数同样来自原版，四段的偏移和落点不可另行取整。</summary>
    static double Bounce(double t)
    {
        if (t < 1 / 2.75)
        {
            return 7.5625 * t * t;
        }
        if (t < 2 / 2.75)
        {
            t -= 1.5 / 2.75;
            return 7.5625 * t * t + .75;
        }
        if (t < 2.5 / 2.75)
        {
            t -= 2.25 / 2.75;
            return 7.5625 * t * t + .9375;
        }
        t -= 2.625 / 2.75;
        return 7.5625 * t * t + .984375;
    }
}

