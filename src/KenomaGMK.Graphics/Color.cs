#nullable enable
using System;

namespace KenomaGMK.Graphics;

/// <summary>非预乘 RGBA 浮点颜色及 GameMaker/HSV 打包转换。透明度与 RGB 分开保留。</summary>
/// <param name="R">红色分量。</param>
/// <param name="G">绿色分量。</param>
/// <param name="B">蓝色分量。</param>
/// <param name="A">不透明度，默认 1。</param>
public readonly record struct Color(float R, float G, float B, float A = 1)
{
    /// <summary>将 0xRRGGBB 的三个字节转换为归一化分量并附加指定 alpha。</summary>
    public static Color Hex(uint rgb, float alpha = 1) =>
        new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);

    /// <summary>GameMaker 打包颜色的低 24 位按 BGR 存储；与 color_get_* 一致。</summary>
    public static Color GameMaker(double packed, float alpha = 1)
    {
        uint bgr = (uint)((Math.Truncate(packed) % 16777216 + 16777216) % 16777216);
        return FromBgr(bgr, alpha);
    }

    /// <summary>从 24 位 BGR 整型转换为归一化 RGBA 颜色。</summary>
    public static Color FromBgr(uint bgr, float alpha = 1) =>
        new((bgr & 255) / 255f, ((bgr >> 8) & 255) / 255f, ((bgr >> 16) & 255) / 255f, alpha);

    // GameMaker draw_set_alpha for the synchronous feedback pass only.
    [ThreadStatic] internal static float? DrawOpacity;
    /// <summary>以当前绘制组的透明度为基准设置局部 alpha。</summary>
    public Color Alpha(double a) => this with { A = (float)Math.Clamp(a, 0, 1) * (DrawOpacity ?? 1) };

    /// <summary>当前绘制组的白色调制色。</summary>
    public static Color White => new(1, 1, 1, DrawOpacity ?? 1);

    /// <summary>色相 h 与饱和度 s 均为 0..1；明度恒为 1。</summary>
    public static Color Hsv(float h, float s)
    {
        h = (h % 1 + 1) % 1;
        float F(float n)
        {
            float k = (n + h * 6) % 6;
            return 1 - s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1));
        }
        return new(F(5), F(3), F(1));
    }

    /// <summary>将当前颜色压缩为 GameMaker 24 位 BGR。</summary>
    public uint ToBgr() =>
        (uint)Math.Clamp(Math.Round(R * 255), 0, 255)
        | ((uint)Math.Clamp(Math.Round(G * 255), 0, 255) << 8)
        | ((uint)Math.Clamp(Math.Round(B * 255), 0, 255) << 16);

    /// <summary>将 0xRRGGBB 转换为 0xBBGGRR。</summary>
    public static uint RgbToBgr(uint rgb) => ((rgb >> 16) & 255u) | (rgb & 0xFF00u) | ((rgb & 255u) << 16);

    /// <summary>从色相和饱和度生成 GameMaker 24 位 BGR。</summary>
    public static uint HsvToBgr(double hue, double saturation = 1)
    {
        double h = ((hue % 1) + 1) % 1 * 6;
        double c = saturation, x = c * (1 - Math.Abs(h % 2 - 1)), m = 1 - c;
        (double r, double g, double b) = h switch
        {
            < 1 => (c, x, 0d),
            < 2 => (x, c, 0d),
            < 3 => (0d, c, x),
            < 4 => (0d, x, c),
            < 5 => (x, 0d, c),
            _ => (c, 0d, x)
        };
        return (uint)Math.Clamp(Math.Round((r + m) * 255), 0, 255)
            | ((uint)Math.Clamp(Math.Round((g + m) * 255), 0, 255) << 8)
            | ((uint)Math.Clamp(Math.Round((b + m) * 255), 0, 255) << 16);
    }

    /// <summary>按原版自定义星体在 HSV 空间插值色调/饱和度，再乘以线性明度。</summary>
    public static Color LerpRgbHsv(uint topRgb, uint bottomRgb, float progress)
    {
        static (float H, float S, float V) ToHsv(uint rgb)
        {
            var c = Hex(rgb);
            float max = Math.Max(c.R, Math.Max(c.G, c.B));
            float min = Math.Min(c.R, Math.Min(c.G, c.B));
            float d = max - min;
            float h = d == 0 ? 0
                : max == c.R ? (c.G - c.B) / d % 6
                : max == c.G ? (c.B - c.R) / d + 2
                : (c.R - c.G) / d + 4;
            return ((h / 6 + 1) % 1, max == 0 ? 0 : d / max, max);
        }
        var a = ToHsv(topRgb);
        var b = ToHsv(bottomRgb);
        float Lerp(float x, float y) => x + (y - x) * progress;
        var baseColor = Hsv(Lerp(a.H, b.H), Lerp(a.S, b.S));
        float v = Lerp(a.V, b.V);
        return new(baseColor.R * v, baseColor.G * v, baseColor.B * v);
    }
}
