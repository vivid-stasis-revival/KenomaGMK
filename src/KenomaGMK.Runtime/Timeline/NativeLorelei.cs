using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>Distorted Fate 与 First Breath 共用的原版回调约定。</summary>
public static class NativeLorelei
{
    /// <summary>Lorelei 重着色使用的原版颜色表。</summary>
    public static readonly uint[] Palette = [14418175, 255, 65462, 16776960, 27391, 55551, 16749568];

    /// <summary>按持续秒数计算 First Breath 的 repeat 次数，取最近偶数舍入。</summary>
    public static int FirstBreathCount(double durationSeconds) => (int)Math.Clamp(
        Math.Round(1 + durationSeconds * 100, MidpointRounding.ToEven), 0, int.MaxValue);

    /// <summary>将事件来源顺序确定性地映射到原版调色板。</summary>
    public static uint Recolor(int eventOrder) => Palette[Math.Min(Palette.Length - 1,
        (int)(ParticleMotion.Hash(unchecked((uint)eventOrder * 65537 + 8171)) * Palette.Length))];

    internal static bool TryAdd(GimmickDefinition? native, ModEvent e, double start, double duration,
        ref double loreleiColor, List<CustomTimeline.LoreleiSlash> slashes, ref double end)
    {
        string? type=native?.HasBehavior("palette-slash")==true ? "palette-slash"
            : native?.HasBehavior("duration-slash")==true ? "duration-slash" : null;
        if(type==null) return false;
        AddBirth(type,e.Name,e.Order,start,duration,ref loreleiColor,slashes);
        end = Math.Max(end, start + 1);
        return true;
    }

    internal static void AddBirth(string type,string name,int sourceOrder,double birth,double duration,
        ref double palette,List<CustomTimeline.LoreleiSlash> slashes,int maxCount=int.MaxValue)
    {
        if(name is not ("lr_slash" or "lr_slash_color")) return;
        if(type=="palette-slash")
        {
            if(name=="lr_slash_color") palette=Recolor(sourceOrder);
            else slashes.Add(new(birth,1,palette,sourceOrder));
        }
        else if(type=="duration-slash")
        {
            int count=Math.Min(maxCount,FirstBreathCount(duration));
            if(count<=0) return;
            slashes.Add(new(birth,count,255,unchecked(sourceOrder*2)));
            if(name=="lr_slash_color") slashes.Add(new(birth,count,0,unchecked(sourceOrder*2+1)));
        }
    }

    /// <summary>Emit the already-selected birth range in the original two blend passes.
    /// The seekable timeline supplies a bounded slice; live events may have equal timestamps.</summary>
    public static void AppendLines(IReadOnlyList<CustomTimeline.LoreleiSlash> births,int first,int end,double time,
        List<NativeLineCommand> lines,ref int order,Func<double,double>? closeTime=null)
    {
        for(int pass=0;pass<2;pass++)
            for(int i=first;i<end;i++)
            {
                var birth=births[i];
                double life=closeTime?.Invoke(birth.Time) ?? 1;
                if (!(life>0)) continue;
                double age=(time-birth.Time)/life;
                if(age<0 || age>=1 || (birth.Color==0)!=(pass==0)) continue;
                float width=(float)(12*(1-age)*(1-age));
                for(int n=0;n<birth.Count;n++)
                {
                    uint seed=unchecked((uint)birth.Index*65537+(uint)n*127+3127);
                    float side=ParticleMotion.Hash(seed)<.5f?0:207;
                    lines.Add(new(new(side+ParticleMotion.Hash(seed+1)*110,-10),new(side+ParticleMotion.Hash(seed+2)*110,190),
                        width,(uint)birth.Color,1,GimmickStages.BeforeRails,pass==0?"alpha":"inverse-destination-zero"){DrawOrder=++order});
                }
            }
    }

}
