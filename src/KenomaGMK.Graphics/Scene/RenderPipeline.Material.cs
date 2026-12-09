#nullable enable
using System;
using System.Collections.Generic;

namespace KenomaGMK.Graphics.Scene;

public static partial class RenderPipeline
{
    public delegate void MaterialDraw<TImage,TTarget>(TTarget output,TImage input,NativeShaderPass program,string? auxiliaryName,TImage auxiliary);

    /// <summary>Lower a material to GPU draws. Samplers referencing transient render targets are
    /// explicit dependencies rather than file names. All paths materialize the requested output.</summary>
    public static void ExecuteMaterial<TImage,TTarget>(NativeShaderPass pass,TImage input,TTarget output,
        Func<Attachment,TTarget> scratch,Func<TTarget,TImage> image,Func<TImage,Extent> size,
        MaterialDraw<TImage,TTarget> draw,Action<TTarget,TImage> copy)
    {
        var eq=EqualityComparer<TImage>.Default;
        if(pass.Shader!=BuiltinMaterial.DiskBlur || !pass.Uniforms.ContainsKey("g_GlowIntensity"))
        {
            if(eq.Equals(input,image(output)))throw new InvalidOperationException("Material cannot sample its destination.");
            draw(output,input,pass,null,default!);return;
        }
        double U(string key,double fallback)=>pass.Uniforms.TryGetValue(key,out var a)&&a.Length!=0?a[0]:fallback;
        double intensity=U("g_GlowIntensity",0);
        if(intensity<=0){if(!eq.Equals(input,image(output)))copy(output,input);return;}
        int count=(int)U("g_GlowQuality",5);
        if(count is <1 or >64)throw new ArgumentOutOfRangeException("g_GlowQuality");
        var schedule=new GlowPasses<double>(U("g_GlowRadius",141),count,intensity);
        double gamma=U("g_GlowGamma",0);
        TImage previous=input,accumulated=input;
        var noSamplers=new Dictionary<string,string>();
        for(int i=0;i<count;i++)
        {
            var blurred=scratch(i%2==0?Attachment.PostBlurA:Attachment.PostBlurB);
            var blurImage=image(blurred);
            if(eq.Equals(previous,blurImage)||eq.Equals(accumulated,blurImage))throw new InvalidOperationException("Blur attachment alias.");
            var extent=size(previous);
            var blur=new NativeShaderPass(BuiltinMaterial.DiskBlur,new Dictionary<string,double[]>{
                ["g_GlowRadius"]=[schedule.Radius],["g_GlowGamma"]=[gamma],
                ["gm_pSurfaceTexelSize"]=[1d/extent.Width,1d/extent.Height]},noSamplers,[],[]);
            draw(blurred,previous,blur,null,default!);
            var target=i==count-1&&!eq.Equals(accumulated,image(output))?output:
                scratch(i%2==0?Attachment.PostAccumA:Attachment.PostAccumB);
            if(eq.Equals(image(target),accumulated)||eq.Equals(image(target),blurImage))throw new InvalidOperationException("Accumulation attachment alias.");
            var combine=new NativeShaderPass(BuiltinMaterial.Combine,new Dictionary<string,double[]>{["intensity"]=[schedule.Tint]},noSamplers,[],["blurred"]);
            draw(target,accumulated,combine,"blurred",blurImage);
            previous=blurImage;accumulated=image(target);schedule.Advance();
        }
        if(!eq.Equals(accumulated,image(output)))copy(output,accumulated);
    }
}
