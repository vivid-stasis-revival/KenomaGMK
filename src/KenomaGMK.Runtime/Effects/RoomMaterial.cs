using System.Numerics;
using System.Text.Json;
using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Effects;

/// <summary>Uniforms and sampler names for one declarative room layer, after chart-track and
/// song-clock evaluation. Samplers contain resource IDs, not GPU handles.</summary>
public sealed record RoomMaterial(string Shader,MaterialUniforms Uniforms,Dictionary<string,string> Samplers)
{
    public readonly record struct State(bool Custom,bool NonBaseEffects,bool NativeColors,Vector4? RecolorTint);

    /// <summary>When a room has not submitted its own filter layers, use the declared stock
    /// gameplay profiles rather than another shader implementing approximations of those filters.</summary>
    public static IEnumerable<RoomMaterial> StockPasses(GameFxProfile.RoomFile profile,double seconds,bool background,
        double contrast,double chroma,bool film,double glow,bool particleContrast,double particleGlow)
    {
        foreach(var layer in profile.Layers.OrderByDescending(l=>l.Depth))
        {
            if(!layer.Enabled || (layer.Depth>=0)!=background)continue;
            bool active=layer.Name switch
            {
                "FX_contrast"=>contrast!=1,"FX_chroma"=>chroma!=0,"FX_film"=>film,"FX_glow"=>glow>0,
                "Effect_1"=>particleContrast,"glow"=>particleGlow>0,_=>false
            };
            if(active)yield return Evaluate(layer,seconds,default,(key,fallback)=>key switch
            {
                "fx_contrast"=>contrast,"fx_chroma_distort"=>chroma,"fx_film"=>film?1:0,"fx_glow"=>glow,
                "fx_particleglow"=>particleGlow,_=>fallback
            });
        }
    }

    public static RoomMaterial Evaluate(GameFxProfile.Layer layer,double seconds,State state,Func<string,double,double> track)
    {
        var uniforms=new MaterialUniforms
        {
            ["gm_pSurfaceDimensions"]=[320,180],["gm_pSurfaceTexelSize"]=[1d/320,1d/180],
            ["gm_pCamOffset"]=[0,0],["gm_pPreMultiplyAlpha"]=[0],["gm_pTime"]=[seconds]
        };
        var samplers=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var (name,value) in layer.Parameters)
        {
            if(value.ValueKind==JsonValueKind.String)samplers.Add(name,value.GetString()!);
            else uniforms[name]=value.ValueKind==JsonValueKind.Array
                ? value.EnumerateArray().Select(n=>n.GetDouble()).ToArray() : [value.GetDouble()];
        }
        foreach(var (name,mod) in layer.ParameterMods)uniforms[name]=[track(mod,0)];
        void Set(string name,double v)=>uniforms[name]=[v];
        double Get(string name)=>uniforms[name][0];
        switch(layer.Filter)
        {
            case "_filter_heathaze": case "_filter_underwater":
                foreach(string key in new[]{"g_Distort1Speed","g_Distort2Speed"})Set(key,Get(key)*seconds%1);
                if(layer.Name=="LBG")
                {
                    double scale=track("BG_ditortScale",0),amount=track("BG_ditortAmount",0);
                    uniforms["g_Distort1Scale"]=[scale,scale];uniforms["g_Distort2Scale"]=[scale,scale];
                    if(!layer.ParameterMods.ContainsKey("g_Distort1Amount"))Set("g_Distort1Amount",amount);
                    Set("g_Distort2Amount",amount);
                }
                if(layer.Name=="FX_chroma")Set("g_Distort2Amount",track("fx_chroma_distort",0));
                if(layer.Name=="FX_underwater")
                {
                    if(!layer.ParameterMods.ContainsKey("g_Distort1Amount"))Set("g_Distort1Amount",track("fx_underwater",0));
                    Set("g_Distort2Amount",track("fx_underwater",0));
                }
                break;
            case "_filter_old_film":
                foreach(string key in new[]{"g_OldFilmFlickerSpeed","g_OldFilmBarSpeed"})Set(key,Get(key)*seconds);
                break;
            case "_filter_colourise":
                if (layer.Name == "tintLayer" && state.Custom && state.NonBaseEffects)
                {
                    // 6222 fx_get_parameter for RGB 0x123456 returns [18,52,86,alpha].
                    uint rgb = (uint)Math.Clamp(track("fx_colorise_col_rgb", 0xffffff), 0, 0xffffff);
                    uniforms["g_TintCol"] = [rgb >> 16, (rgb >> 8) & 255, rgb & 255, track("fx_colorise_col_alpha", 1)];
                    Set("g_Intensity", track("fx_colorise_intensity", 0));
                }
                if(layer.Name=="FX_contrast")Set("g_Intensity",1-track("fx_contrast",1));
                if(layer.Name=="FX_red")
                {
                    if(state.Custom)Set("g_Intensity",track("fx_red_intensity",0));
                    if(state.RecolorTint is {} c)uniforms["g_TintCol"]=[c.X,c.Y,c.Z,c.W];
                }
                break;
            case "_filter_twirl_distort" when state.Custom&&state.NonBaseEffects&&layer.Name=="FX_twirl":
                Set("g_DistortAngle",track("fx_twirl",0));break;
            case "_filter_hue" when layer.Name=="FX_hue"&&(state.Custom||state.NativeColors):
                Set("g_HueShift",track("fx_hue_hue",0));Set("g_HueSaturation",track("fx_hue_saturation",1));break;
            case "_filter_posterise":
                Set("g_ColourLevels",Math.Max(.000001,track(state.Custom?"fx_posterize":layer.ParameterMods.GetValueOrDefault("g_ColourLevels","fx_posterize"),0)));break;
            case "_effect_glow" when !layer.ParameterMods.ContainsKey("g_GlowIntensity"):
                if(layer.Name=="FX_glow")Set("g_GlowIntensity",track("fx_glow",0));
                if(layer.Name=="glow")Set("g_GlowIntensity",track("fx_particleglow",.5));break;
        }
        bool optimized = layer.Filter == "_effect_glow" && layer.Name is "glow" or "FX_glow"
            && uniforms.TryGetValue("g_GlowQuality", out var quality) && quality is [5]
            && uniforms.TryGetValue("g_GlowGamma", out var gamma) && gamma is [0]
            && uniforms.TryGetValue("g_GlowRadius", out var radius) && radius is [var r]
            && r == (layer.Name == "glow" ? 256 : 141);
        return new(optimized ? KenomaGMK.Graphics.Scene.BuiltinMaterial.OptimizedGlow : layer.Filter+"_shader",uniforms,samplers);
    }
}
