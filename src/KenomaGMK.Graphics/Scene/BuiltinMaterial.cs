using System.Collections.Generic;
using System.IO;

namespace KenomaGMK.Graphics.Scene;

/// <summary>Engine-authored terminal quantization, bm_max accumulation, and logical material-to-shader mapping.
/// These are not aliases of the original room posterise shader, whose rounding is intentionally different.</summary>
public static class BuiltinMaterial
{
    public const string CustomMain = "shader_custom_gimmick";
    public const string CopyTint = "kenoma_copy_tint";
    public const string CopyTintFragmentSource = "#version 450\nin vec2 v_vTexcoord;uniform sampler2D gm_BaseTexture;uniform vec4 tint;out vec4 fragColor;void main(){vec4 c=texture(gm_BaseTexture,v_vTexcoord);fragColor=vec4(c.rgb*tint.rgb*tint.a,c.a*tint.a);}";
    public const string Posterize = "kenoma_posterize", Combine = "kenoma_glow_combine";
    public const string PosterizeFragmentSource = "#version 330 core\nin vec2 v_vTexcoord;uniform sampler2D gm_BaseTexture;uniform float levels;out vec4 fragColor;void main(){vec4 c=texture(gm_BaseTexture,v_vTexcoord);float n=max(2.,levels);fragColor=vec4(floor(c.rgb*n)/n,c.a);}";
    public const string CombineFragmentSource = "#version 330 core\nin vec2 v_vTexcoord;uniform sampler2D gm_BaseTexture,blurred;uniform float intensity;out vec4 fragColor;void main(){vec3 dst=texture(gm_BaseTexture,v_vTexcoord).rgb;vec4 src=texture(blurred,v_vTexcoord);src.rgb*=intensity;fragColor=vec4(src.rgb*src.a+dst*(1.-src.rgb),1);}";
    public const string DiskBlur = "_effect_glow_shader";
    public const string LargeBlur = "_filter_large_blur_shader";

    public static readonly (string Material, string FileName)[] ShaderFiles =
    [
        (CustomMain, "custom.frag"),
        (DiskBlur, "disk-glow.frag"),
        (LargeBlur, "large-blur.frag"),
        ("_filter_old_film_shader", "old-film.frag"),
        ("_filter_edgedetect_shader", "edge.frag"),
        ("_filter_heathaze_shader", "heathaze.frag"),
        ("_filter_underwater_shader", "water.frag"),
        ("_filter_colourise_shader", "colourise.frag"),
        ("_filter_hue_shader", "hue.frag"),
        ("_filter_colour_balance_shader", "colour-balance.frag"),
        ("_filter_contrast_shader", "contrast.frag"),
        ("_filter_posterise_shader", "room-posterize.frag"),
        ("_filter_twirl_distort_shader", "native-twirl.frag"),
        ("_filter_zoom_blur_shader", "native-zoom.frag")
    ];

    public static bool TryResolveInlineFragment(string materialName, out string source)
    {
        switch (materialName)
        {
            case Combine:
                source = CombineFragmentSource;
                return true;
            case Posterize:
                source = PosterizeFragmentSource;
                return true;
            case CopyTint:
                source = CopyTintFragmentSource;
                return true;
            default:
                source = "";
                return false;
        }
    }

    public static bool TryResolveShaderFileName(string materialName, out string fileName)
    {
        fileName = materialName switch
        {
            CustomMain => "custom.frag",
            DiskBlur => "disk-glow.frag",
            LargeBlur => "large-blur.frag",
            "_filter_old_film_shader" => "old-film.frag",
            "_filter_edgedetect_shader" => "edge.frag",
            "_filter_heathaze_shader" => "heathaze.frag",
            "_filter_underwater_shader" => "water.frag",
            "_filter_colourise_shader" => "colourise.frag",
            "_filter_hue_shader" => "hue.frag",
            "_filter_colour_balance_shader" => "colour-balance.frag",
            "_filter_contrast_shader" => "contrast.frag",
            "_filter_posterise_shader" => "room-posterize.frag",
            "_filter_twirl_distort_shader" => "native-twirl.frag",
            "_filter_zoom_blur_shader" => "native-zoom.frag",
            _ => ""
        };
        return fileName.Length > 0;
    }

    public static string ResolveShaderFileName(string materialName) =>
        TryResolveShaderFileName(materialName, out var fileName)
            ? fileName
            : throw new InvalidDataException("Unknown Kenoma material: " + materialName);

    public static NativeShaderPass Glow(double intensity, double radius, int quality, double gamma) => new(DiskBlur,
        new Dictionary<string, double[]>
        {
            ["g_GlowIntensity"] = [intensity],
            ["g_GlowRadius"] = [radius],
            ["g_GlowQuality"] = [quality],
            ["g_GlowGamma"] = [gamma]
        }, new Dictionary<string, string>(), [], []);

    public static NativeShaderPass Quantize(double levels) => new(Posterize,
        new Dictionary<string, double[]> { ["levels"] = [levels] }, new Dictionary<string, string>(), [], []);
}
