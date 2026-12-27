using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Effects;

/// <summary>声明式房间 FX 的开关。仅离散开关使用指定容差，连续 shader 参数由渲染端直接传入。</summary>
public static class RoomVisibility
{
    /// <summary>比较门限并可接受极小的 tween 舍入误差。</summary>
    public static bool Enabled(double value, double threshold = .5, double tolerance = 1e-9) =>
        value > threshold || Math.Abs(value - threshold) <= tolerance;

    /// <summary>按显式 mod、已知层名、初始可见状态的顺序决定是否合成。foregroundOnly 限制未识别的层只在负深度合成。</summary>
    public static bool Active(string name, bool enabled, bool visible, int depth, string? visibilityMod,
        bool customObject, bool nonBaseFx, bool nativeColors, bool foregroundOnly,
        Func<string, double> mod, double tolerance = 1e-9)
    {
        if (!enabled) return false;
        if (customObject && !nonBaseFx && name is "FX_edge" or "FX_red" or "FX_hue" or "FX_underwater"
            or "FX_posterize" or "FX_twirl" or "FX_zoom") return false;
        if (visibilityMod != null && !customObject) return Enabled(mod(visibilityMod), tolerance: tolerance);
        return name switch
        {
            "FX_film" => Enabled(mod("fx_film"), tolerance: tolerance),
            "tintLayer" when customObject => visible && nonBaseFx && mod("fx_colorise_intensity") != 0,
            "FX_twirl" when customObject => visible && mod("fx_twirl") != 0,
            "FX_edge" => customObject && nonBaseFx ? Enabled(mod("fx_edge"), tolerance: tolerance) : visible,
            "FX_chroma" or "FX_contrast" or "FX_glow" => visible,
            "FX_red" => customObject ? nonBaseFx && Enabled(mod("fx_red"), tolerance: tolerance)
                : nativeColors ? Enabled(mod("fx_red"), tolerance: tolerance) : visible,
            "FX_hue" or "FX_underwater" => (!customObject || nonBaseFx) && visible,
            "FX_posterize" => mod("fx_posterize_vis") != 0,
            _ => (!foregroundOnly || depth < 0) && visible
        };
    }

    /// <summary>按 GameFxProfile 图层判断前景滤镜启用条件。</summary>
    public static bool IsForegroundActive(GameFxProfile.Layer layer, bool customObject, bool nonBaseFxEnabled,
        bool nativeColorControls, Func<string, double> mod) =>
        Active(layer.Name, layer.Enabled, layer.Visible, layer.Depth, layer.VisibilityMod,
            customObject, nonBaseFxEnabled, nativeColorControls, true, mod);
}

/// <summary>Resolve only the named public posterize pass. Native rooms apply their
/// declared filter at room depth before Draw_74 samples the application surface.</summary>
public static class CommonPostOrder
{
    public const string PosterizeLayer = "FX_posterize";
    public enum PosterizePass { None, AtRoomDepth, AfterShaderRoom, AfterShaderFallback }

    // null means absent. A present but hidden/disabled layer never activates the fallback.
    public static PosterizePass ResolvePosterize(bool customObject, bool? roomActive, double fallbackVisibility) => roomActive switch
    {
        true => PosterizePass.AtRoomDepth,
        false => PosterizePass.None,
        null => fallbackVisibility != 0 ? PosterizePass.AfterShaderFallback : PosterizePass.None
    };
}
