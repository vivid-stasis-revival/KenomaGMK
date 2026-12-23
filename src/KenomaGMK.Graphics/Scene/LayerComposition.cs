using System.Numerics;

namespace KenomaGMK.Graphics.Scene;

/// <summary>分段合成时使用的半开区间；相邻区间的公共端点只归后一段。</summary>
public readonly record struct LayerRange(double Minimum, double Maximum)
{
    /// <summary>沿用两个宿主逐层筛除的比较顺序；NaN 在旧数据中通过两侧的排除条件。</summary>
    public bool Includes(double value) => !(value < Minimum || value >= Maximum);

    /// <summary>由 GameMaker 的深度范围 (minimum, maximum] 得到图片优先级范围。深度取负前先转 double，兼容 Int32.MinValue。</summary>
    public static LayerRange FromDescendingDepth(int minimum, int maximum) => new(-(double)maximum, -(double)minimum);
}

/// <summary>世界层与游玩轨道共用的标准深度/VSP 优先级切分边界（priority = -depth）。</summary>
public static class PlayfieldLayerBands
{
    public const float TrackBottom = 165f;
    public const string DefaultRailsSprite = "sp_laneOverlay";
    public const string LegacyRailsFrameSprite = "sp_lg_asset_frame";
    public const string DefaultHoldOverlaySprite = "sp_holdnote_overlay";
    public const string LegacyHoldOverlaySprite = "sp_lg_asset_receptors";

    public readonly record struct LegacyRailFill(Rect Bounds, uint Rgb);

    public static readonly LegacyRailFill[] LegacyRailFills =
    [
        new(new(115, 0, 22, 144), 0x002323u),
        new(new(137, 0, 1, 144), 0x006363u),
        new(new(138, 0, 22, 144), 0x002323u),
        new(new(160, 0, 1, 144), 0x333e7cu),
        new(new(161, 0, 22, 144), 0x270027u),
        new(new(183, 0, 1, 144), 0x600060u),
        new(new(184, 0, 22, 144), 0x270027u)
    ];

    /// <summary>Shared playfield selection, opacity and fixed-judgment proxy split policy.</summary>
    public readonly record struct PlayfieldOverlayPlan(
        bool DrawRails,
        bool LegacyRails,
        string RailsSprite,
        float RailsAlpha,
        bool SplitFieldForFixedJudgment,
        bool DrawHoldOverlay,
        string HoldOverlaySprite,
        int HoldOverlayFrame,
        bool HoldOverlayFromSequence,
        float HoldOverlayAlpha);

    public const double PreFieldMaxPriority = -200;
    public const double AfterRailsMaxPriority = -100;
    public const double BeforeHoldOverlayMaxPriority = 0;
    public const double BeforeSubtitlesMaxPriority = 10;
    public const double BeforeCheckerMaxPriority = 50;
    public const double BeforeNotesMaxPriority = 350;
    // 6222 handle_judgement_normal/wide create both the outline and its particles at depth -375.
    public const double BeforeHitFeedbackMaxPriority = 375;
    public const double BeforeCoversMaxPriority = 400;
    public const double BeforeHudMaxPriority = 1000;

    public enum Layer { Rails, AfterRails, FixedJudgment, HoldOverlay, BeforeNotes, Subtitles, Checker, Notes, Covers, HitFeedback }

    /// <summary>Execute the depth bands of the playable field, not the final GUI. Each host
    /// resolves its own images, input feedback and working target; neither orders these bands.</summary>
    public static void Draw(System.Action<Layer> draw,System.Action<double,double> images)
    {
        draw(Layer.Rails);
        draw(Layer.AfterRails);
        images(PreFieldMaxPriority,AfterRailsMaxPriority);
        draw(Layer.FixedJudgment);
        images(AfterRailsMaxPriority,BeforeHoldOverlayMaxPriority);
        draw(Layer.HoldOverlay);
        draw(Layer.BeforeNotes);
        images(BeforeHoldOverlayMaxPriority,BeforeSubtitlesMaxPriority);
        draw(Layer.Subtitles);
        images(BeforeSubtitlesMaxPriority,BeforeCheckerMaxPriority);
        draw(Layer.Checker);
        images(BeforeCheckerMaxPriority,BeforeNotesMaxPriority);
        draw(Layer.Notes);
        images(BeforeNotesMaxPriority,BeforeHitFeedbackMaxPriority);
        draw(Layer.HitFeedback);
        images(BeforeHitFeedbackMaxPriority,BeforeCoversMaxPriority);
        draw(Layer.Covers);
        images(BeforeCoversMaxPriority,BeforeHudMaxPriority);
    }

}

/// <summary>以图片中心为原点的四个世界坐标。角命名与后端三角形绕序无关。</summary>
public readonly record struct ImageQuad(Vector2 TopLeft, Vector2 TopRight, Vector2 BottomLeft, Vector2 BottomRight)
{
    /// <summary>Map the original (possibly atlas-trimmed) pixel bounds through a sprite pose.</summary>
    public static ImageQuad FromPixels(Matrix3x2 pose, float x, float y, float width, float height) => new(
        Vector2.Transform(new(x,y),pose), Vector2.Transform(new(x+width,y),pose),
        Vector2.Transform(new(x,y+height),pose), Vector2.Transform(new(x+width,y+height),pose));

    public static Matrix3x2 SpritePose(Vector2 origin, Vector2 scale, float angle, Vector2 position) =>
        Matrix3x2.CreateTranslation(-origin) * Matrix3x2.CreateScale(scale)
        * Matrix3x2.CreateRotation(-angle * System.MathF.PI / 180) * Matrix3x2.CreateTranslation(position);

    /// <summary>变换四个归一化局部角；矩阵已包含宿主图像尺寸、旋转、偏移及缩放。</summary>
    public static ImageQuad Transform(Matrix3x2 matrix) => new(
        Vector2.Transform(new(-.5f,-.5f),matrix), Vector2.Transform(new(.5f,-.5f),matrix),
        Vector2.Transform(new(-.5f,.5f),matrix), Vector2.Transform(new(.5f,.5f),matrix));
}
