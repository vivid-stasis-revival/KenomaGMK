namespace KenomaGMK.Runtime.Definitions;

/// <summary>绘制项属性的一段缓动。Property 限 x/y/scaleX/scaleY/alpha/angle；Delay 与 Duration 单位为秒，两者之和不超过 60。
/// 按 Delay 稳定排序后依次覆盖，同一属性的后一段结果覆盖前一段。</summary>
public class DrawingTween
{
    /// <summary>缓动控制的坐标、缩放、透明度或角度属性键。</summary>
    public string Property { get; set; } = "alpha";
    /// <summary>从绘制项触发至缓动开始的秒数。</summary>
    public double Delay { get; set; }
    /// <summary>缓动的持续秒数，0 表示直接使用终值。</summary>
    public double Duration { get; set; }
    /// <summary>缓动起点的属性值。</summary>
    public double From { get; set; }
    /// <summary>缓动终点的属性值。</summary>
    public double To { get; set; }
    /// <summary>插值曲线名，默认使用 linear。</summary>
    public string Ease { get; set; } = "linear";
    /// <summary>返回指定属性在 age 秒的值。多个已开始的缓动按列表顺序覆盖；未匹配时保留 initial。</summary>
    public static double Value<T>(IReadOnlyList<T> tweens, string property, double age, double initial,
        Func<string,double,double> ease) where T : DrawingTween
    {
        double value = initial;
        for (int i = 0; i < tweens.Count; i++)
        {
            var tween = tweens[i];
            if (tween.Property == property && age >= tween.Delay)
                value = tween.Duration <= 0 ? tween.To : tween.From + (tween.To - tween.From)
                    * ease(tween.Ease, (age - tween.Delay) / tween.Duration);
        }
        return value;
    }
}
