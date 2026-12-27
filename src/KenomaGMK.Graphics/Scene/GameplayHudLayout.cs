using System;
using System.Globalization;

namespace KenomaGMK.Graphics.Scene;

/// <summary>Shared 320×180 gameplay HUD geometry. Ages are elapsed seconds, not frame counts.
/// Supply positive infinity before the first hit. Layout is stateless to support seeking.</summary>
public static class GameplayHudLayout
{
    public const int FirstGlyph = 32, GlyphSpacing = -7;
    public readonly record struct ScoreSlot(int Frame, int X, int Y, int TextX, int TextY);
    public static ScoreSlot Score => new(0, 259, 2, 290, 1);
    public static ScoreSlot ExScore => new(2, 259, 18, 295, 19);
    public static string Whole(double score) => Math.Round(score).ToString(CultureInfo.InvariantCulture);

    public readonly record struct ComboPose(float ModernY, float LegacyY, float LabelY);
    static double Decay(double age) => Math.Pow(1 - Math.Clamp(age, 0, 1), 5);
    public static ComboPose Combo(double age)
    {
        float y = 4 + (float)(3 * Decay(age));
        return new(y + 7, y - 3, y + 19);
    }
    public static double DustOffset(double advance) => advance / 2 + 6;

    public readonly record struct JudgementPose(string Sprite, int Frame, float X, float Y, float Scale);
    public static JudgementPose Judgement(int tier, double age, int offset, bool classic, bool legacySkin)
    {
        double pop = Decay(age * 2);
        return new(classic || legacySkin ? "sp_judgements" : "sp_judgements_2", tier + 1, 160,
            24 + offset + (classic ? (float)(3 * pop) : 0), classic ? 1 : (float)(1 + .125 * pop));
    }

    static readonly string[] Names = ["A.CRITICAL", "CRITICAL", "GREAT", "GOOD", "FAILED"];
    static readonly uint[] Colors = [0xFFA100, 0xFFE049, 0x00FF21, 0x00FFFF, 0xFF0000];
    public static double TextAlpha(double age) => Math.Clamp(13 - 6 * age, 0, 1);
    public static uint TextRgb(int tier) => Colors[tier];
    public static string Text(int tier, long combo) => Names[tier] + " " + combo.ToString(CultureInfo.InvariantCulture);
}
