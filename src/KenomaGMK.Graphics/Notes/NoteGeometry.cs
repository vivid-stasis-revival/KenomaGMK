using System;
using System.Numerics;

namespace KenomaGMK.Graphics.Notes;

/// <summary>长条在当前帧所处的渲染阶段。</summary>
public enum NoteHoldPhase : byte
{
    Incoming = 0,
    Held = 1,
    Released = 2
}

/// <summary>Driven 非零时在普通音符通道绘制的白色判定基准线。</summary>
public readonly record struct DrivenJudgmentLine(Rect Bounds, Color Color);

/// <summary>单条已求值的音符/长条绘制命令（320×180 逻辑空间）。</summary>
public readonly record struct NoteDrawCommand(
    int Type,
    int Lane,
    float X,
    float Y,
    float EndY,
    double Alpha,
    float Rotation,
    bool IsHold,
    bool HoldPressed);

/// <summary>320×180、Y 轴向下的逻辑场地中，芯片和 bumper 共用的锚点补偿、轨道映射与通用可见性规则。</summary>
public static class NoteGeometry
{
    /// <summary>逐轨缓存槽数（0..3 为普通轨道，4..6 为宽键轨道，第 7 槽保留）。</summary>
    public const int LogicalLaneCount = 8;
    public const double VisibleMinY = -25;
    public const double VisibleMaxY = 205;
    public const double ReleasedHoldAlphaMultiplier = .5;
    public const float DrivenLineX = 114f;
    public const float DrivenLineWidth = 93f;
    public const float DrivenLineHeight = 1f;

    /// <summary>判断音符类型是否属于宽键系（1=bumper、7=bumper mine、8=timing bumper）。</summary>
    public static bool IsWideType(int type) => type is 1 or 7 or 8;

    /// <summary>将谱面音符类型与轨号映射为统一逻辑轨道索引（普通 0..3，宽键 4..6）。</summary>
    public static int LogicalLane(int type, int lane) => IsWideType(type) ? 4 + lane : lane;

    public static bool IsChartLane(int type, int lane) => (uint)lane < (IsWideType(type) ? 3u : 4u);

    public static (int First, int Last) CoveredLanes(int type, int lane) =>
        (lane, IsWideType(type) ? lane + 1 : lane);

    /// <summary>将 [0, 1] 的对齐选项映射为逻辑像素偏移（top=3，bottom=-4）。</summary>
    public static double AlignmentOffset(double normalizedAlignment) => 3 - 7 * Math.Clamp(normalizedAlignment, 0, 1);

    /// <summary>判断音符或长条在纵向上是否进入可见区域；已按住长条保留向下超出 205 的尾部延伸。</summary>
    public static bool IsVerticallyVisible(double y, double endY, bool pressedHolds) =>
        !(Math.Max(y, endY) < VisibleMinY || (!pressedHolds && Math.Min(y, endY) > VisibleMaxY));

    /// <summary>应用长条释放后的透明度折减规则（不额外 Clamp）。</summary>
    public static double ResolveAlpha(double laneAlpha, bool isHold, NoteHoldPhase phase) =>
        isHold && phase == NoteHoldPhase.Released ? laneAlpha * ReleasedHoldAlphaMultiplier : laneAlpha;

    /// <summary>按 driven 值与当前判定线纵坐标生成 Driven 判定线绘制命令。</summary>
    public static bool TryBuildDrivenLine(double driven, double targetY, bool pressedHolds, out DrivenJudgmentLine line)
    {
        if (pressedHolds || driven == 0)
        {
            line = default;
            return false;
        }
        line = new(new Rect(DrivenLineX, (float)targetY, DrivenLineWidth, DrivenLineHeight), Color.White);
        return true;
    }

    /// <summary>音符中心在 320×180 逻辑空间的横坐标；bumper 原点比 chip 靠右 11 像素。</summary>
    public static float LaneX(int type, int lane) => LaneX(IsWideType(type), lane);

    /// <summary>以宽键标记和谱面轨道号计算 320×180 逻辑横坐标。</summary>
    public static float LaneX(bool wide, int chartLane) => (wide ? 137 : 126) + 23 * chartLane;

    /// <summary>以度数判断不对称精灵原点应补偿的一个逻辑像素。按原 Draw 事件直接对余数加 450，避免二次归一化在边界改变结果。</summary>
    public static Vector2 SpriteAnchor(float x, float y, double degrees, bool bumper)
    {
        double remainder = degrees % 360;
        if (bumper && (remainder + 450) % 360 >= 180) x += 1;
        if ((remainder + 360) % 360 >= 180) y += 1;
        return new(x, y);
    }

    /// <summary>6222 point sampling selects the upper row at exact half-pixel ties.
    /// Leave rotated, scaled and non-tie placements to the normal rasterizer.</summary>
    public static float ResolveSpriteY(float y, float degrees, float pixelScale)
    {
        if (degrees % 360 != 0 || pixelScale != 1f) return y;
        float row = MathF.Floor(y);
        return y - row == .5f ? row : y;
    }
}

/// <summary>长按在排序后的两个端帽及本体位置。上侧使用 hold_end，下侧在未按住时使用 hold_start。</summary>
public readonly struct HoldGeometry
{
    /// <summary>上侧端帽的逻辑 Y。</summary>
    public float Upper { get; }
    /// <summary>下侧端帽的逻辑 Y。</summary>
    public float Lower { get; }
    /// <summary>已按下时下侧端帽不再绘制。</summary>
    public bool Pressed { get; }
    /// <summary>本体绘制起点，比上侧端帽低四像素。</summary>
    public float BodyTop => Upper + 4;
    /// <summary>本体下侧边界。未按住时为下侧端帽让出三像素。</summary>
    public float BodyBottom => Pressed ? Lower + 4 : Lower - 3;
    /// <summary>整张本体精灵的纵向拉伸长度；极短的未按住长按不拉伸。</summary>
    public float BodyLength => Math.Max(0, Math.Abs(Lower - Upper) - (Pressed ? 0 : 7));

    public bool DrawHead => !Pressed;

    public bool ClipPlayfieldBody(out float top, out float height, out float relativeTop, out float relativeHeight) =>
        ClipBody(-8, 188, out top, out height, out relativeTop, out relativeHeight);

    public bool ClipLegacyPlayfieldBody(int lane, double overlay, out float top, out float height, out Color edge, out Color fill) =>
        ClipLegacy200Body(-8, 188, lane >= 2, overlay, out top, out height, out edge, out fill);

    /// <summary>输入已求值、含音符对齐偏移的起止 Y。只对谱面尾锚加六，再排序。按下后两端均限制到 y=140。</summary>
    public HoldGeometry(float startY, float endY, bool pressed)
    {
        endY += 6;
        if (endY > startY) (startY, endY) = (endY, startY);
        Upper = pressed ? Math.Min(endY, 140) : endY;
        Lower = pressed ? Math.Min(startY, 140) : startY;
        Pressed = pressed;
    }

    /// <summary>按调用方给出的逻辑边界裁剪本体并计算原有 UV 的纵向子范围。完全不可见或退化时返回 false。</summary>
    public bool ClipBody(float minY, float maxY, out float top, out float height, out float relativeTop, out float relativeHeight)
    {
        top = Math.Max(minY, BodyTop);
        float bottom = Math.Min(maxY, BodyBottom);
        height = bottom - top;
        relativeTop = relativeHeight = 0;
        if (!(bottom > top)) return false;
        float length = BodyBottom - BodyTop;
        relativeTop = (top - BodyTop) / length;
        relativeHeight = height / length;
        return true;
    }

    /// <summary>CGM legacy200：替换 24×1 的条身，先按原有端帽计算长度，再扩展并裁剪。
    /// 左侧在 Allison 叠加时向现代几何和配色过渡；右侧始终使用粉色。端帽不随本体扩展移动。</summary>
    public bool ClipLegacy200Body(float minY, float maxY, bool right, double overlay,
        out float top, out float height, out Color edge, out Color fill)
    {
        double mix = right || !double.IsFinite(overlay) ? 0 : Math.Clamp(overlay, 0, 1);
        float legacy = (float)(1 - mix);
        float start = BodyTop - 6 * legacy;
        // 对超长条直接从下端帽推回边界，避免 start + BodyLength 抵消造成抖动。
        float end = Math.Max(BodyTop, BodyBottom) + (Pressed ? 0 : 7) * legacy;
        top = Math.Max(minY, start);
        height = Math.Min(maxY, end) - top;
        float channel(int a, int b) => (float)Math.Truncate(a + (b - a) * mix) / 255;
        edge = right ? Color.Hex(0xffb4f5) : new(channel(180, 206), channel(237, 255), channel(255, 233));
        fill = right ? Color.Hex(0xff8cef) : new(channel(140, 180), channel(228, 255), channel(255, 220));
        return height > 0;
    }
}
