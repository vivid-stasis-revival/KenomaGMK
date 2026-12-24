#nullable enable
using System;
using KenomaGMK.Graphics.Notes;

namespace KenomaGMK.Graphics.Scene;

/// <summary>单条轨道的按键起止时间区间（秒）。</summary>
public readonly record struct LanePressInterval(double Press, double Release);

/// <summary>已求值的单条轨道光效绘制描述（320×180 逻辑空间）。</summary>
public readonly record struct LaneBeamQuad(
    int Lane,
    Rect Bounds,
    Color Color,
    bool UseLegacySprite,
    int LegacyFrame);

/// <summary>
/// 6222 o_pressindicator 轨道光效的公共常量、衰减曲线、颜色、几何与 1×144 透明度渐变规则。
/// 无堆分配；采样与绘制评估均写入调用方提供的 Span。
/// </summary>
public static class LaneBeam
{
    public const int LaneCount = 4;
    public const double RiseSeconds = .0625;
    public const double ReleaseSeconds = .25;
    public const float BaseWidth = 22f;
    public const float BaseHeight = 144f;
    public const float AnchorY = 144f;
    public const double ModernAlphaScale = .25;
    public const double LegacyAlphaScale = 1.0;

    public const uint LeftColorRgb = 0x0099FFu;
    public const uint GreenLeftColorRgb = 0x00FF11u;
    public const uint RightColorRgb = 0xFF0095u;
    public const string LegacySpriteName = "sp_lg_press";
    public const int RampTextureHeight = 144;

    /// <summary>三次缓出衰减：(clamp(1 - t, 0, 1))^3。</summary>
    public static float CubicDecay(double t)
    {
        float left = (float)Math.Clamp(1 - t, 0, 1);
        return left * left * left;
    }

    /// <summary>双精度三次剩余比例，供 GimmickTimeline 跨样式切换时的连续补间复用。</summary>
    public static double CubicRemaining(double dt, double duration)
    {
        double x = Math.Clamp(1 - dt / duration, 0, 1);
        return x * x * x;
    }

    /// <summary>无 UI 样式切换时，由单条轨道的按压/释放时刻直接计算宽高缩放。</summary>
    public static (float Width, float Height) EvaluateScale(double press, double release, double time)
    {
        if (!double.IsFinite(press) || double.IsNaN(release) || !double.IsFinite(time) || time < press)
            return (0, 0);
        return (CubicDecay((time - release) / ReleaseSeconds), 1 - CubicDecay((time - press) / RiseSeconds));
    }

    /// <summary>
    /// 按单条轨道的按压/释放时刻以及已排序的 UI 样式切换时间序列计算宽高缩放；
    /// 无切换点时退化为 <see cref="EvaluateScale(double, double, double)"/>，有切换点时从切换瞬间的缩放连续重新补间。
    /// </summary>
    public static (float Width, float Height) EvaluateScale(
        double press,
        double release,
        double time,
        ReadOnlySpan<double> uiTransitionTimes)
    {
        if (!double.IsFinite(press) || double.IsNaN(release) || !double.IsFinite(time) || time < press)
            return (0, 0);
        if (uiTransitionTimes.IsEmpty)
            return EvaluateScale(press, release, time);

        double width = 1, start = press, missingHeight = 1;
        int index = 0;
        while (index < uiTransitionTimes.Length && uiTransitionTimes[index] <= press)
            index++;
        for (; index < uiTransitionTimes.Length && uiTransitionTimes[index] <= time; index++)
        {
            double at = uiTransitionTimes[index];
            if (at < release)
                missingHeight *= CubicRemaining(at - start, RiseSeconds);
            else
                width *= CubicRemaining(at - Math.Max(start, release), ReleaseSeconds);
            start = at;
        }
        if (time >= release)
            return ((float)(width * CubicRemaining(time - Math.Max(start, release), ReleaseSeconds)), 1);
        return (1, (float)(1 - missingHeight * CubicRemaining(time - start, RiseSeconds)));
    }

    /// <summary>生成 1×144 白色垂直渐隐 RGBA 像素数据（顶行全透明，底行不透明）。</summary>
    public static void WriteAlphaRampRgba(Span<byte> rgba)
    {
        if (rgba.Length < RampTextureHeight * 4)
            throw new ArgumentException("Lane beam alpha ramp requires 144 * 4 RGBA bytes.", nameof(rgba));
        for (int y = 0; y < RampTextureHeight; y++)
        {
            int i = y * 4;
            rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;
            rgba[i + 3] = (byte)Math.Round(255 * Math.Max(0, y - 1) / 142d);
        }
    }

    /// <summary>返回指定轨道的光效配色（右侧粉红、左侧蓝或 greenleft 绿）。</summary>
    public static uint LaneColorRgb(int lane, bool greenLeft) =>
        lane >= 2 ? RightColorRgb : greenLeft ? GreenLeftColorRgb : LeftColorRgb;

    /// <summary>
    /// 将四条轨道的归一化缩放转换为可直接提交的绘制四边形。
    /// 返回写入 <paramref name="output"/> 的有效光效数量（0..4）。
    /// </summary>
    public static int EvaluateQuads(
        ReadOnlySpan<(float Width, float Height)> scales,
        double opacity,
        double backgroundAlpha,
        bool legacy,
        bool greenLeft,
        Span<LaneBeamQuad> output)
    {
        if (scales.Length < LaneCount)
            throw new ArgumentException("Expected four lane beam scales.", nameof(scales));
        if (output.Length < LaneCount)
            throw new ArgumentException("Output span must hold at least four lane beams.", nameof(output));

        double alpha = (legacy ? LegacyAlphaScale : ModernAlphaScale) * opacity * backgroundAlpha;
        if (alpha <= 0)
            return 0;

        bool oldArt = legacy && !greenLeft;
        int written = 0;
        for (int lane = 0; lane < LaneCount; lane++)
        {
            float width = BaseWidth * scales[lane].Width;
            float height = BaseHeight * scales[lane].Height;
            if (!(width > 0 && height > 0))
                continue;
            var color = (oldArt ? Color.White : Color.Hex(LaneColorRgb(lane, greenLeft))).Alpha(alpha);
            float x = NoteGeometry.LaneX(false, lane) - width / 2;
            output[written++] = new LaneBeamQuad(
                lane,
                new Rect(x, AnchorY - height, width, height),
                color,
                oldArt,
                lane / 2);
        }
        return written;
    }
}
