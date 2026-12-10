#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.RegularExpressions;

namespace KenomaGMK.Graphics.Scene;

/// <summary>一块字幕的局部变换、行距、总高度、首行纵坐标以及通用 GameMaker 断行工具。</summary>
public readonly record struct CustomTextLayout(Matrix3x2 Matrix, float Step, float Height, float Top)
{
    /// <summary>对齐值先四舍五入再对 3 取模，负数同样落进 0-2：0=左/上，1=中，2=右/下。</summary>
    public static int Mod3(double value) => ((int)Math.Round(value) % 3 + 3) % 3;

    /// <summary>按 GameMaker draw_text_ext 在空格处断行；maxWidth <= 0 时只按显式换行分段。</summary>
    public static List<string> WrapLines(string text, double maxWidth, Func<string, float>? measure)
    {
        var rows = new List<string>();
        foreach (string paragraph in text.Replace("\r", "").Replace("\t", "    ").Split('\n'))
        {
            if (maxWidth <= 0 || measure == null)
            {
                rows.Add(paragraph);
                continue;
            }
            string row = "";
            foreach (string token in Regex.Split(paragraph, "(?<= )"))
            {
                if (row.Length > 0 && measure(row + token.TrimEnd()) > maxWidth)
                {
                    rows.Add(row.TrimEnd());
                    row = "";
                }
                row += token;
            }
            rows.Add(row.TrimEnd());
        }
        return rows;
    }

    /// <summary>
    /// 采用 GameMaker 字幕的旋转方向（角度制），围绕文本原点依次缩放、旋转和平移。
    /// 行距为负时沿用字体高度；对齐编号 0、1、2 对应顶、中、底。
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
