namespace KenomaGMK.Runtime.Effects;

/// <summary>Receives evaluated uniform lanes immediately; the supplied span is borrowed.</summary>
public interface IUniformWriter
{
    void Write(string name, ReadOnlySpan<double> values);
}

public sealed class MaterialUniforms : Dictionary<string,double[]>, IUniformWriter
{
    public void Write(string name, ReadOnlySpan<double> values) => this[name] = values.ToArray();
}

public static class CustomMaterial
{
    public const string Shader = "shader_custom_gimmick";

    /// <summary>CGMK 1.15 o_csm_crt_renderer.finishCapture. Only the main shader may be pixelized.</summary>
    public static IEnumerable<KenomaGMK.Graphics.Scene.NativeShaderPass> CrtPasses(int width, int height, Func<string,double> mod)
    {
        static KenomaGMK.Graphics.Scene.NativeShaderPass Pass(string name, MaterialUniforms values,
            params (string Unit, string Sprite)[] textures)
        {
            var samplers = textures.ToDictionary(t => t.Unit, t => t.Sprite);
            return new("sh_OLDTVFilter_" + name, values, samplers, samplers.Keys.ToArray(), name == "Tube" ? ["t_texMask"] : []);
        }
        double aspect = (double)width / height;
        double dx = 1 / (225 * aspect), dy = 1d / 225;
        double dirt = mod("fx_crt_dirt"), bleeding = mod("fx_crt_bleeding"), chromatic = mod("fx_crt_chromatic");
        double scanline = mod("fx_crt_scanline"), tube = mod("fx_crt_tube");
        yield return Pass("Noise", new()
        {
            ["f_magnetudeNoise"] = [mod("fx_crt_noise")], ["f_offsetNoise"] = [0],
            ["f_magnetudeStatic"] = [.025 * .025], ["f_magnetudeDirt"] = [dirt * dirt]
        }, ("t_texNoise","sprNoise1"), ("t_texStatic","sprStatic1"), ("t_texDirt","sprNoise1"));
        yield return Pass("Composite", new()
        {
            ["f_screenWidth"] = [dx], ["f_screenHeight"] = [dy], ["f_distortion"] = [mod("fx_crt_distortion")],
            ["f_artifact"] = [.02], ["f_fringing"] = [.1], ["a_kernel"] = [1,-2,1]
        });
        if (bleeding != 0) yield return Pass("Bleeding", new()
        {
            ["f_screenWidth"] = [dx], ["f_screenHeight"] = [dy], ["f_bleeding"] = [bleeding]
        });
        yield return Pass("Television", new()
        {
            ["f_screenWidth"] = [dx], ["f_brightness"] = [.1], ["f_contrast"] = [1.1 / .916],
            ["f_saturation"] = [0], ["f_sharpness"] = [mod("fx_crt_sharpness")]
        });
        if (chromatic != 0) yield return Pass("Chromatic", new()
        {
            ["f_magnetudeChromatic"] = [chromatic * chromatic]
        }, ("t_texChromatic","sprChromatic1"));
        if (scanline > 0) yield return Pass("Scanline", new()
        {
            ["f_screenWidth"] = [360 * aspect], ["f_screenHeight"] = [360], ["f_magnetude"] = [1 - scanline]
        }, ("t_texScanline","sprScanline1"));
        if (tube > 0) yield return Pass("Tube", new() { ["f_magnetudeTube"] = [tube] }, ("t_texMask","sprMaskWide1"));
    }
    public const string NoiseSampler = "samplerRandom";
    public const string NoiseSprite = "sp_noise2";
    public const string NoisePage = "GameFX/sp_noise2.png";
    static readonly (string Uniform,string Track)[] Scalars =
    [
        ("fx_inv","fx_inv"),("uGrayAmp","gray"),("uFishAmp","fish"),("uVigAmp","vig"),("uHDistortAmp","hdistort"),
        ("uVDistortAmp","vdistort"),("uHnoise","uhnoise"),("bloom","bloom"),("glitchAmp","glitchamp"),
        ("stime","glitchoffset"),("abX","abx"),("abY","aby"),("aberrationx","barrelabx"),("aberrationy","barrelaby")
    ];

    /// <summary>判断当前轨道快照是否开启了任何非恒等自定义主滤镜控制。</summary>
    public static bool IsActive(Func<string,double> mod)
    {
        foreach(var (_,track) in Scalars)
            if(track!="glitchoffset" && mod(track)!=0) return true;
        if(mod("barrel")+mod("barrel2")!=0 || mod("posx")!=0 || mod("posy")!=0) return true;
        if(mod("sina")!=0 || mod("cosa")!=0 || mod("tana")!=0) return true;
        for(int i=1;i<=4;i++) if(mod("twa"+i)!=0) return true;
        return false;
    }

    /// <summary>Draw_74 uses the song clock in seconds and independent wave periods since CGMK 1.15.</summary>
    public static void Evaluate(double seconds, Func<string,double> mod, IUniformWriter output)
    {
        output.Write("time",[seconds]);
        foreach(var (name,track) in Scalars) output.Write(name,[mod(track)]);
        output.Write("uBarrelAmp",[mod("barrel")+mod("barrel2")]);
        output.Write("move",[mod("posx"),mod("posy")]);
        for(int i=1;i<=4;i++) output.Write("twist"+i,[mod("twx"+i),mod("twy"+i),mod("twa"+i)*.6,mod("twr"+i)]);
        output.Write("sinm",[mod("sina"),mod("sinp"),mod("sino")]);
        output.Write("cosm",[mod("cosa"),mod("cosp"),mod("coso")]);
        output.Write("tanm",[mod("tana"),mod("tanp"),mod("tano")]);
    }
}
