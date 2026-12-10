using System;

namespace KenomaGMK.Graphics.Notes;

/// <summary>Decoded image plus its placement within the untrimmed sprite. No private textures belong in the engine.</summary>
public sealed record SkinPixels(int Width,int Height,int OriginX,int OriginY,int TargetX,int TargetY,
    int TargetWidth,int TargetHeight,int ImageWidth,int ImageHeight,byte[] Rgba)
{
    internal int Pixel(int x,int y)
    {
        x-=TargetX; y-=TargetY;
        if ((uint)x >= (uint)TargetWidth || (uint)y >= (uint)TargetHeight) return -1;
        return ((y*ImageHeight/TargetHeight)*ImageWidth + x*ImageWidth/TargetWidth)*4;
    }
}

public static class PartialSkinMix
{
    public const int AtlasWidth=107, AtlasHeight=22;
    static readonly string[] bands=["chip","hold","bumper","bumper_timing"];
    public static ReadOnlySpan<string> Bands => bands;

    /// <summary>Source straight-alpha over, followed by source 8-bit rounding. For custom skins the normal
    /// frame defines the output extent; room-native mixing uses the replacement's extent. Both align origins.</summary>
    public static void WriteBand(Span<byte> output,int stride,SkinPixels normal,SkinPixels overlay,
        double amount,bool normalBasis,bool direct=false)
    {
        if(!double.IsFinite(amount)||amount<0||amount>1)throw new ArgumentOutOfRangeException(nameof(amount));
        var basis=normalBasis&&!direct?normal:overlay;
        if(stride<basis.Width || output.Length < checked(((basis.Height-1)*stride+basis.Width)*4))
            throw new ArgumentException("Partial skin band does not fit its destination.");
        static byte Pack(float c)=>(byte)Math.Clamp(MathF.Floor(c*255+.5f),0,255);
        for(int y=0;y<basis.Height;y++)for(int x=0;x<basis.Width;x++)
        {
            int n=normal.Pixel(x+normal.OriginX-basis.OriginX,y+normal.OriginY-basis.OriginY);
            int a=overlay.Pixel(x+overlay.OriginX-basis.OriginX,y+overlay.OriginY-basis.OriginY);
            int dst=(y*stride+x)*4;
            if(direct)
            {
                if(a<0)output.Slice(dst,4).Clear(); else overlay.Rgba.AsSpan(a,4).CopyTo(output.Slice(dst,4));
                continue;
            }
            float na=n<0?0:normal.Rgba[n+3]/255f, aa=a<0?0:overlay.Rgba[a+3]/255f*(float)amount;
            float alpha=aa+na*(1-aa);
            for(int c=0;c<3;c++)
            {
                float nc=n<0?0:normal.Rgba[n+c]/255f, ac=a<0?0:overlay.Rgba[a+c]/255f;
                output[dst+c]=Pack(alpha>0?(ac*aa+nc*na*(1-aa))/alpha:0);
            }
            output[dst+3]=Pack(alpha);
        }
    }
}
