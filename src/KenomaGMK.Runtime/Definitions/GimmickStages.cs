namespace KenomaGMK.Runtime.Definitions;

/// <summary>固定的渲染合成阶段标识。</summary>
public static class GimmickStages
{
    public const string Background = "background";
    public const string BehindMask = "behind-mask";
    public const string SceneInvert = "scene-invert";
    public const string Mask = "mask";
    public const string MaskInvert = "mask-invert";
    public const string BeforeJacket = "before-jacket";
    public const string Multiply = "multiply";
    public const string AfterJacket = "after-jacket";
    public const string BeforeRails = "before-rails";
    public const string AfterRails = "after-rails";
    public const string BeforePlayfield = "before-playfield";
    public const string FixedJudgment = "fixed-judgment";
    public const string BeforeHoldOverlay = "before-hold-overlay";
    public const string BeforeNotes = "before-notes";
    public const string EarlyGui = "early-gui";
    public const string Scene = "scene";
    public const string BeforePost = "before-post";
    public const string AfterEffects = "after-effects";
    public const string Desktop = "desktop";
    public const string Gui = "gui";
    public const string Subtitles = "subtitles";
    public const string Cover = "cover";

    public static readonly string[] All =
    [
        BeforeRails, AfterRails, BeforePlayfield, FixedJudgment, BeforeHoldOverlay, BeforeNotes, BeforePost, AfterEffects, Gui
    ];
}
