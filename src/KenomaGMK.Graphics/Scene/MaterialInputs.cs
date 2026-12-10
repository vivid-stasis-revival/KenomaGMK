#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KenomaGMK.Graphics.Scene;

public readonly record struct MaterialImage<T>(T Image,RenderPipeline.Extent Extent);
public readonly record struct MaterialSlot<T>(string Name,MaterialImage<T> Resource,bool Repeat,bool Linear);

/// <summary>Resolve reflected sampler order, transient pass inputs and original resource IDs before recording a draw.</summary>
public sealed class MaterialInputs<T>
{
    public MaterialSlot<T>[] Slots { get; }
    public IReadOnlyDictionary<string,RenderPipeline.Extent> Extents { get; }

    public MaterialInputs(NativeShaderPass pass,IReadOnlyList<string> layout,MaterialImage<T> primary,
        Func<string,bool,bool,MaterialImage<T>> load,string? auxiliaryName=null,MaterialImage<T> auxiliary=default,bool linearSource=false)
    {
        Slots=new MaterialSlot<T>[layout.Count];
        var extents=new Dictionary<string,RenderPipeline.Extent>(StringComparer.Ordinal);
        for(int i=0;i<layout.Count;i++)
        {
            string name=layout[i];
            bool temp=name==auxiliaryName;
            bool external=pass.Samplers.TryGetValue(name,out var id);
            bool source=!external && !temp && (i==0 || name=="gm_BaseTexture");
            bool repeat=!source && !pass.ClampSamplers.Contains(name,StringComparer.Ordinal);
            bool linear=(source && linearSource)||pass.LinearSamplers.Contains(name,StringComparer.Ordinal);
            var image=temp?auxiliary:external?load(id!,repeat,linear):source?primary:
                throw new InvalidDataException($"Shader {pass.Shader} sampler {name} has no resource.");
            if(image.Extent.Width<=0||image.Extent.Height<=0)throw new InvalidDataException($"Invalid sample extent: {pass.Shader}/{name}");
            Slots[i]=new(name,image,repeat,linear);
            if(!source)extents.Add(name,image.Extent);
        }
        Extents=extents;
    }
}
