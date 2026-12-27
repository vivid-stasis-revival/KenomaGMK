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
    // GameMaker bm_max multiplies RGB by source alpha. Alpha uses the same
    // factors: As*As + Ad*(1-As), not an unconditional opaque result.
    public const string CombineFragmentSource = "#version 330 core\nin vec2 v_vTexcoord;uniform sampler2D gm_BaseTexture,blurred;uniform float intensity;out vec4 fragColor;void main(){vec4 dst=texture(gm_BaseTexture,v_vTexcoord);vec4 src=texture(blurred,v_vTexcoord);src.rgb*=intensity;fragColor=src*src.a+dst*(1.-src);}";
    public const string DiskBlur = "_effect_glow_shader";
    public const string OptimizedGlow = "shader_optimized_glow";
    // 6222 uses this disk kernel for both gameplay glow objects, not the generic gamma-weighted effect.
    public const string OptimizedGlowFragmentSource = """
        #version 330 core
        in vec2 v_vTexcoord;
        in vec4 v_vColour;
        uniform sampler2D gm_BaseTexture;
        uniform vec2 gm_pSurfaceTexelSize;
        uniform float g_GlowRadius;
        out vec4 fragColor;
        void main() {
            vec2 offset = vec2(0.1666667 * g_GlowRadius, 0.0);
            mat2 turn = mat2(-0.7373688, -0.6754904, 0.6754904, -0.7373688);
            float r = 1.0, sum = 0.0;
            vec4 color = vec4(0.0);
            for (int i = 0; i < 36; ++i) {
                r += 0.48184812891336154 / r;
                offset = offset * turn;
                float w = 1.0 / r;
                color += w * texture(gm_BaseTexture, v_vTexcoord + offset * (r - 1.0) * gm_pSurfaceTexelSize);
                sum += w;
            }
            fragColor = v_vColour * (color / sum);
        }
        """;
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
            case OptimizedGlow:
                source = OptimizedGlowFragmentSource;
                return true;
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
