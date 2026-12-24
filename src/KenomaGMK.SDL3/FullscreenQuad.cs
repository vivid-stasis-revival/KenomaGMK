using System;
using System.IO;
using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

/// <summary>Surface quad with procedural vertices. Borrow the device and return an owned vertex stage.</summary>
public static class FullscreenQuad
{
    public static nint CreateStage(nint device, ShaderLibrary library, uint format)
    {
        using var stream=typeof(FullscreenQuad).Assembly.GetManifestResourceStream("fullscreen.vert.spv")
            ?? throw new FileNotFoundException("Embedded fullscreen geometry shader missing.");
        byte[] source=new byte[checked((int)stream.Length)];
        stream.ReadExactly(source);
        var code=library.Prepare(source,0,format,"0/0");
        bool late=library.StartupCompleted || library.Options.Mode==ShaderCompilationMode.OnDemand;
        library.RecordShaderPreparation(late,builtIn:true,unexpected:library.StartupCompleted);
        var stage=ShaderStage.Create(device,code.Span,GpuBackend.EntryPointFor(format),format,0,0,0,"surface quad");
        library.RecordGpuShaderCreation(late,builtIn:true,unexpected:library.StartupCompleted);
        return stage;
    }

    public static void Draw(nint pass)=>SDL_DrawGPUPrimitives(pass,6,1,0,0);
    [DllImport(SdlLibrary.Name,CallingConvention=CallingConvention.Cdecl)]
    static extern void SDL_DrawGPUPrimitives(nint pass,uint count,uint instances,uint first,uint firstInstance);
}
