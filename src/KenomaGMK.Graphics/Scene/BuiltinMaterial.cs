using System.Collections.Generic;
namespace KenomaGMK.Graphics.Scene;

/// <summary>Engine-authored terminal quantization and bm_max accumulation. These are not
/// aliases of the original room posterise shader, whose rounding is intentionally different.</summary>
public static class BuiltinMaterial
{
    public const string CopyTint="kenoma_copy_tint";
    public const string CopyTintFragmentSource="#version 450\nin vec2 v_vTexcoord;uniform sampler2D gm_BaseTexture;uniform vec4 tint;out vec4 fragColor;void main(){vec4 c=texture(gm_BaseTexture,v_vTexcoord);fragColor=vec4(c.rgb*tint.rgb*tint.a,c.a*tint.a);}";
    public const string Posterize="kenoma_posterize", Combine="kenoma_glow_combine";
    public const string PosterizeFragmentSource = "#version 330 core\nin vec2 v_vTexcoord;uniform sampler2D gm_BaseTexture;uniform float levels;out vec4 fragColor;void main(){vec4 c=texture(gm_BaseTexture,v_vTexcoord);float n=max(2.,levels);fragColor=vec4(floor(c.rgb*n)/n,c.a);}";
    public const string CombineFragmentSource = "#version 330 core\nin vec2 v_vTexcoord;uniform sampler2D gm_BaseTexture,blurred;uniform float intensity;out vec4 fragColor;void main(){vec3 dst=texture(gm_BaseTexture,v_vTexcoord).rgb;vec4 src=texture(blurred,v_vTexcoord);src.rgb*=intensity;fragColor=vec4(src.rgb*src.a+dst*(1.-src.rgb),1);}";
    public const string DiskBlur="_effect_glow_shader";
    public static NativeShaderPass Glow(double intensity,double radius,int quality,double gamma)=>new(DiskBlur,
        new Dictionary<string,double[]>{["g_GlowIntensity"]=[intensity],["g_GlowRadius"]=[radius],
            ["g_GlowQuality"]=[quality],["g_GlowGamma"]=[gamma]},new Dictionary<string,string>(),[],[]);
    public static NativeShaderPass Quantize(double levels)=>new(Posterize,
        new Dictionary<string,double[]>{["levels"]=[levels]},new Dictionary<string,string>(),[],[]);
}
