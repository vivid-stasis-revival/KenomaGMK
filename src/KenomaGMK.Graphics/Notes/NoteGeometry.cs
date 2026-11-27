using System;
using System.Numerics;

namespace KenomaGMK.Graphics.Notes;

/// <summary>320×180、Y 轴向下的逻辑场地中，芯片和 bumper 共用的锚点补偿。</summary>
public static class NoteGeometry
{
    /// <summary>以度数判断不对称精灵原点应补偿的一个逻辑像素。按原 Draw 事件直接对余数加 450，避免二次归一化在边界改变结果。</summary>
    public static Vector2 SpriteAnchor(float x, float y, double degrees, bool bumper)
    {
        double remainder = degrees % 360;
        if (bumper && (remainder + 450) % 360 >= 180) x += 1;
        if ((remainder + 360) % 360 >= 180) y += 1;
        return new(x, y);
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
}
