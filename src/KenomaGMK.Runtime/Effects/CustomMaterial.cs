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
    public const string NoiseSampler = "samplerRandom";
    public const string NoiseSprite = "sp_noise2";
    public const string NoisePage = "GameFX/sp_noise2.png";
    static readonly (string Uniform,string Track)[] Scalars =
    [
        ("uGrayAmp","gray"),("uFishAmp","fish"),("uVigAmp","vig"),("uHDistortAmp","hdistort"),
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

    /// <summary>Draw_74 values use the song clock in seconds. The cosine period deliberately
    /// comes from sinp, as in the source event. Neither amplitude nor UV is rescaled.</summary>
    public static void Evaluate(double seconds, Func<string,double> mod, IUniformWriter output)
    {
        output.Write("time",[seconds]);
        foreach(var (name,track) in Scalars) output.Write(name,[mod(track)]);
        output.Write("uBarrelAmp",[mod("barrel")+mod("barrel2")]);
        output.Write("move",[mod("posx"),mod("posy")]);
        for(int i=1;i<=4;i++) output.Write("twist"+i,[mod("twx"+i),mod("twy"+i),mod("twa"+i)*.6,mod("twr"+i)]);
        output.Write("sinm",[mod("sina"),mod("sinp"),mod("sino")]);
        output.Write("cosm",[mod("cosa"),mod("sinp"),mod("coso")]);
        output.Write("tanm",[mod("tana"),mod("tanp"),mod("tano")]);
    }
}
