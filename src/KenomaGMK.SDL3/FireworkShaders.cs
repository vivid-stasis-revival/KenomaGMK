using System.IO;

namespace KenomaGMK.SDL3;

/// <summary>The same mask equations serve source-compiling and portable-SPIR-V hosts.</summary>
public static class FireworkShaders
{
    static Stream Resource(string name) => typeof(FireworkShaders).Assembly.GetManifestResourceStream(name)
        ?? throw new FileNotFoundException("Missing firework shader",name);
    static string ReadEquations()
    {
        using var stream=Resource("firework.glsl");
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd();
    }
    const string Header="#version 330 core\nin vec2 v_vTexcoord; in vec4 v_vColour; uniform sampler2D gm_BaseTexture; out vec4 fragColor;\n";
    static readonly string Equations=ReadEquations();
    public static string CutoutSource {get;}=Header+Equations+"\nvoid main(){fragColor=fireworkCutout(texture(gm_BaseTexture,v_vTexcoord)*v_vColour);}";
    public static string CompositeSource {get;}=Header+Equations+"\nvoid main(){fragColor=fireworkComposite(texture(gm_BaseTexture,v_vTexcoord).rg,v_vColour);}";
    public static nint Create(nint device,uint format,ShaderLibrary library,bool composite)
    {
        string name=composite?"firework_composite.frag.spv":"firework_cutout.frag.spv";
        uint samplers=composite?1u:2u, uniforms=composite?1u:0u;
        using var stream=Resource(name);
        var bytes=new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        var code=library.Prepare(bytes,1,format,$"{samplers}/{uniforms}");
        bool late=library.StartupCompleted || library.Options.Mode==ShaderCompilationMode.OnDemand;
        library.RecordShaderPreparation(late,builtIn:true,unexpected:library.StartupCompleted);
        var shader=ShaderStage.Create(device,code.Span,GpuBackend.EntryPointFor(format),format,1,samplers,uniforms,name);
        library.RecordGpuShaderCreation(late,builtIn:true,unexpected:library.StartupCompleted);
        return shader;
    }
}
