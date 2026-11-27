using System;
using System.Numerics;

namespace KenomaGMK.Graphics.Scene;

/// <summary>一块字幕的局部变换、行距、总高度和首行纵坐标，单位均为逻辑像素。</summary>
public readonly record struct CustomTextLayout(Matrix3x2 Matrix, float Step, float Height, float Top)
{
    /// <summary>
    /// 采用 GameMaker 字幕的旋转方向（角度制），围绕文本原点依次缩放、旋转和平移。
    /// 行距为负时沿用字体高度；对齐编号 0、1、2 对应顶、中、底。
    /// 字体测宽、断行和宿主的对齐值取整由调用方提供。
    /// </summary>
    public static CustomTextLayout Create(float x, float y, float scale, float degrees, float lineHeight,
        double separation, int rowCount, int verticalAlignment)
    {
        float step = separation < 0 ? lineHeight : (float)separation;
        float height = lineHeight + (rowCount - 1) * step;
        float top = verticalAlignment switch { 1 => -height / 2, 2 => -height, _ => 0 };
        var matrix = Matrix3x2.CreateScale(scale)
            * Matrix3x2.CreateRotation(-degrees * MathF.PI / 180)
            * Matrix3x2.CreateTranslation(x, y);
        return new(matrix, step, height, top);
    }
}
