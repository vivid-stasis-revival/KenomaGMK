#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KenomaGMK.Graphics.Scene;

/// <summary>Reflected std140 material layout emitted by MaterialBake. Offsets are vec4 slots.</summary>
public sealed class MaterialLayout
{
    public sealed class Field
    {
        public string Name {get;set;}="";
        public string Type {get;set;}="";
        public int Offset {get;set;}
        public int Components {get;set;}
        public int Count {get;set;}
    }
    public string Name {get;set;}="";
    public int Vectors {get;set;}
    public Field[] Fields {get;set;}=[];
    public string[] Samplers {get;set;}=[];

    public byte[] Bind(NativeShaderPass pass,double seconds, RenderPipeline.Extent source,
        IReadOnlyDictionary<string,RenderPipeline.Extent> resources,bool premultiplied)
    {
        var block=new byte[checked(Vectors*16)];
        foreach(var field in Fields)
        {
            var data=ResolveUniform(field.Name,pass,seconds,source,resources,premultiplied);
            if(data==null)continue;
            UniformBlock.Write<double>(block,checked(field.Offset*16),field.Components,field.Count,
                field.Type is "int" or "bool",data);
        }
        return block;
    }
    /// <summary>Resolve source-provided values first, then generated GameMaker surface/sampler uniforms.
    /// This is shared by baked std140 blocks and source-compiled host programs.</summary>
    public static double[]? ResolveUniform(string field,NativeShaderPass pass,double seconds,RenderPipeline.Extent source,
        IReadOnlyDictionary<string,RenderPipeline.Extent> resources,bool premultiplied)
    {
        double[]? data=premultiplied && field=="gm_pPreMultiplyAlpha"?[1]:pass.Uniforms.GetValueOrDefault(field);
        // SDL3 reflects scalar arrays as name[0], name[1], ... with a 16-byte stride.
        // GameMaker uploads one contiguous list under the base name. A baked
        // array or an explicitly indexed binding must keep its original layout.
        int start = data == null && field.EndsWith(']') ? field.LastIndexOf('[') : -1;
        if (start > 0 &&
            int.TryParse(field.AsSpan(start + 1, field.Length - start - 2),
                System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index) &&
            pass.Uniforms.TryGetValue(field[..start], out var values) && (uint)index < (uint)values.Length)
            data = [values[index]];
        if(data==null || data.Any(v=>!double.IsFinite(v)))
        {
            if(field=="__nativeVertexColor")data=[1,1,1,1];
            else if(field=="gm_pSurfaceDimensions")data=[source.Width,source.Height];
            else if(field=="gm_pSurfaceTexelSize")data=[1d/source.Width,1d/source.Height];
            else if(field=="gm_pTime")data=[seconds];
            else foreach(var (name,size) in resources)
            {
                if(field==name+"TexelSize")data=[1d/size.Width,1d/size.Height];
                if(field==name+"Dimensions")data=[size.Width,size.Height];
            }
        }
        if(data==null)return null;
        if(data.Any(v=>!double.IsFinite(v)||Math.Abs(v)>float.MaxValue))throw new InvalidDataException($"Material {pass.Shader} has unresolved uniform {field}.");
        return data;
    }

}
