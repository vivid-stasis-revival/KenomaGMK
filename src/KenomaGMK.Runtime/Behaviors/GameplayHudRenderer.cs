using KenomaGMK.Graphics.Scene;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>Atlas and font operations only. Coordinates are in the 320x180 scene.</summary>
public interface IGameplayHudSink
{
    void Sprite(string name, int frame, float x, float y, double alpha, float scale = 1, uint rgb = 0xffffff);
    void Text(string text, float x, float y, uint rgb, double alpha, bool centered = true, bool credits = false);
    void Graph(int y);
    void Digit(int frame, float x, float y);
    void LegacyDigits(string text, float x, float y);
    void Overlay(bool footer, double alpha);
    void Title(float x, float y, double alpha);
    void CustomBadge(float x, float y, double alpha);
}

public readonly record struct HudFeedback(string TopText, double ComboAge, double HitAge, int Tier, long Combo,
    int SpriteMode, bool TextEnabled, bool LegacyDigits, bool ShowCombo, NativeHudCounter? Counter,
    int TextY, bool OutlineCorners, bool CenterAdvance);

/// <summary>Ordered, allocation-free command dispatch; hosts supply elapsed seconds and score snapshots.</summary>
public static class GameplayHudRenderer
{
    const uint White = 0xffffff;
    public static void Proxy<T>(double? score, double? ex, double alpha, ref T sink) where T : IGameplayHudSink
    {
        if (alpha <= 0) return;
        sink.Overlay(false, alpha);
        if (score.HasValue) Score(GameplayHudLayout.Score, score.Value, true, alpha, ref sink);
        if (ex.HasValue) Score(GameplayHudLayout.ExScore, ex.Value, false, alpha, ref sink);
        sink.Text("Escape", 38, 4, White, alpha, false);
    }

    static void Score<T>(GameplayHudLayout.ScoreSlot slot, double value, bool credits, double alpha, ref T sink)
        where T : IGameplayHudSink
    {
        sink.Sprite("sp_2024cc_score", slot.Frame, slot.X, slot.Y, alpha);
        sink.Text(GameplayHudLayout.Whole(value), slot.TextX, slot.TextY, White, alpha, true, credits);
    }

    public static void Fixed<T>(int difficulty, int labelFrame, int number, double alpha, ref T sink)
        where T : IGameplayHudSink
    {
        if (alpha <= 0) return;
        sink.Overlay(true, alpha);
        sink.Title(3, 168, alpha);
        if (number < 0) { sink.CustomBadge(274, 167, alpha); return; }
        sink.Sprite("sp_newdifficultyindicator", difficulty, 274, 167, alpha);
        sink.Sprite("sp_newdifficultylevel", labelFrame, 278, 171, .3 * alpha, rgb: 0);
        sink.Sprite("sp_newdifficultylevel", labelFrame, 277, 170, alpha);
        sink.Sprite("sp_newdifficultynumbers", number, 301, 170, .3 * alpha, rgb: 0);
        sink.Sprite("sp_newdifficultynumbers", number, 300, 169, alpha);
    }

    public static float? Measure(string text, IReadOnlyList<int[]>? bounds, out float center)
    {
        float pen = 0, left = float.MaxValue, right = float.MinValue;
        center = 0;
        if (bounds == null) return null;
        foreach (var c in text)
        {
            int frame = c - GameplayHudLayout.FirstGlyph;
            if ((uint)frame >= bounds.Count) continue;
            int width = bounds[frame][2];
            if (c != ' ') { left = Math.Min(left, pen); right = Math.Max(right, pen + width); }
            pen += width + GameplayHudLayout.GlyphSpacing;
        }
        if (right < left) return null;
        center = (left + right) / 2;
        return pen;
    }

    /// <summary>False suppresses subsequent spectator timing and particle overlays.</summary>
    public static bool Feedback<T>(in HudFeedback input, IReadOnlyList<int[]>? bounds, ref T sink)
        where T : IGameplayHudSink
    {
        string text = input.Counter?.Text ?? input.TopText;
        if (input.ShowCombo && text.Length > 0)
        {
            var pose = GameplayHudLayout.Combo(input.ComboAge);
            bool drawn = input.LegacyDigits;
            if (drawn) sink.LegacyDigits(text, 160, pose.LegacyY);
            else if (Measure(text, bounds, out var center) is { } advance)
            {
                float pen = 160 - (input.CenterAdvance ? (advance - GameplayHudLayout.GlyphSpacing) / 2 : center);
                foreach (char c in text)
                {
                    int frame = c - GameplayHudLayout.FirstGlyph;
                    if ((uint)frame >= bounds!.Count) continue;
                    if (c != ' ') sink.Digit(frame, pen, pose.ModernY);
                    pen += bounds[frame][2] + GameplayHudLayout.GlyphSpacing;
                }
                drawn = true;
            }
            if (drawn && input.Counter is { } counter) sink.Text(counter.Label, 160, pose.LabelY, White, 1);
        }
        if (input.Counter?.HideJudgement == true) return false;
        if (input.SpriteMode == 3) sink.Graph(24 + (input.Counter?.JudgementOffset ?? 0));
        if (!double.IsFinite(input.HitAge)) return true;
        if (input.SpriteMode is 1 or 2)
        {
            var hit = GameplayHudLayout.Judgement(input.Tier, input.HitAge, input.Counter?.JudgementOffset ?? 0,
                input.SpriteMode == 2, input.LegacyDigits);
            sink.Sprite(hit.Sprite, hit.Frame, hit.X, hit.Y, 1, hit.Scale);
        }
        double fade = GameplayHudLayout.TextAlpha(input.HitAge);
        if (!input.TextEnabled || fade <= 0) return true;
        string label = GameplayHudLayout.Text(input.Tier, input.Combo);
        int y = input.TextY;
        if (input.OutlineCorners)
        {
            for (int dy = -1; dy <= 1; dy += 2)
                for (int dx = -1; dx <= 1; dx++) sink.Text(label, 160 + dx, y + dy, 0, fade);
        }
        sink.Text(label, 159, y, 0, fade);
        sink.Text(label, 161, y, 0, fade);
        if (!input.OutlineCorners)
        {
            sink.Text(label, 160, y - 1, 0, fade);
            sink.Text(label, 160, y + 1, 0, fade);
        }
        sink.Text(label, 160, y, GameplayHudLayout.TextRgb(input.Tier), fade);
        return true;
    }
}
