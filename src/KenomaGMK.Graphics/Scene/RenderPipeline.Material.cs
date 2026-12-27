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
        MaterialDraw<TImage,TTarget> draw,Action<TTarget,TImage> copy,
        Func<int,TTarget>? glowSurface = null, bool reuseGlow = false)
    {
        var eq=EqualityComparer<TImage>.Default;
        if(pass.Shader is not (BuiltinMaterial.DiskBlur or BuiltinMaterial.OptimizedGlow) || !pass.Uniforms.ContainsKey("g_GlowIntensity"))
        {
            if(eq.Equals(input,image(output)))throw new InvalidOperationException("Material cannot sample its destination.");
            draw(output,input,pass,null,default!);return;
        }
        double U(string key,double fallback)=>pass.Uniforms.TryGetValue(key,out var a)&&a.Length!=0?a[0]:fallback;
        double intensity=U("g_GlowIntensity",0);
        // A persistent GM object updates its five surfaces even when its tint is black.
        if(intensity<=0 && glowSurface==null){if(!eq.Equals(input,image(output)))copy(output,input);return;}
        if(reuseGlow && glowSurface==null)throw new ArgumentException("No glow surfaces to reuse.");
        int count=(int)U("g_GlowQuality",5);
        if(count is <1 or >64)throw new ArgumentOutOfRangeException("g_GlowQuality");
        var schedule=new GlowPasses<double>(U("g_GlowRadius",141),count,intensity);
        // 6222 optimized glow uses a packed RGB tint, not draw_set_alpha.
        // A half-intensity cut measured across all five passes uses 128, not 127.
        double tint=pass.Shader==BuiltinMaterial.OptimizedGlow
            ? Math.Round(Math.Clamp(intensity,0,1)*255)/255 : schedule.Tint;
        double gamma=U("g_GlowGamma",0);
        TImage previous=input,accumulated=input;
        var noSamplers=new Dictionary<string,string>();
        for(int i=0;i<count;i++)
        {
            var blurred=glowSurface!=null ? glowSurface(i) :
                scratch(i%2==0?Attachment.PostBlurA:Attachment.PostBlurB);
            var blurImage=image(blurred);
            if(eq.Equals(previous,blurImage)||eq.Equals(accumulated,blurImage))throw new InvalidOperationException("Blur attachment alias.");
            var extent=size(previous);
            var kernel=new Dictionary<string,double[]>{
                ["g_GlowRadius"]=[schedule.Radius],["gm_pSurfaceTexelSize"]=[1d/extent.Width,1d/extent.Height]};
            if(pass.Shader==BuiltinMaterial.DiskBlur) kernel["g_GlowGamma"]=[gamma];
            var blur=new NativeShaderPass(pass.Shader,kernel,noSamplers,[],[]);
            if(!reuseGlow)draw(blurred,previous,blur,null,default!);
            var target=i==count-1&&!eq.Equals(accumulated,image(output))?output:
                scratch(i%2==0?Attachment.PostAccumA:Attachment.PostAccumB);
            if(eq.Equals(image(target),accumulated)||eq.Equals(image(target),blurImage))throw new InvalidOperationException("Accumulation attachment alias.");
            var combine=new NativeShaderPass(BuiltinMaterial.Combine,new Dictionary<string,double[]>{["intensity"]=[tint]},noSamplers,[],["blurred"]);
            draw(target,accumulated,combine,"blurred",blurImage);
            previous=blurImage;accumulated=image(target);schedule.Advance();
        }
        if(!eq.Equals(accumulated,image(output)))copy(output,accumulated);
    }
}
