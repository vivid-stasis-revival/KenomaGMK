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
            double[]? data=premultiplied && field.Name=="gm_pPreMultiplyAlpha"?[1]:pass.Uniforms.GetValueOrDefault(field.Name);
            if(data==null || data.Any(v=>!double.IsFinite(v)))
            {
                if(field.Name=="__nativeVertexColor")data=[1,1,1,1];
                else if(field.Name=="gm_pSurfaceDimensions")data=[source.Width,source.Height];
                else if(field.Name=="gm_pSurfaceTexelSize")data=[1d/source.Width,1d/source.Height];
                else if(field.Name=="gm_pTime")data=[seconds];
                else foreach(var (name,size) in resources)
                {
                    if(field.Name==name+"TexelSize")data=[1d/size.Width,1d/size.Height];
                    if(field.Name==name+"Dimensions")data=[size.Width,size.Height];
                }
            }
            if(data==null)continue;
            if(data.Any(v=>!double.IsFinite(v)))throw new InvalidDataException($"Material {Name} has unresolved uniform {field.Name}.");
            UniformBlock.Write<double>(block,checked(field.Offset*16),field.Components,field.Count,
                field.Type is "int" or "bool",data);
        }
        return block;
    }
}
