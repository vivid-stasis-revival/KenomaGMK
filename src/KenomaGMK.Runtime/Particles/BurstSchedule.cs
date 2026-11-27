using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Particles;

/// <summary>粒子爆发事件。Time 为歌曲秒数，播放配置中的倒计时值仍以毫秒计。</summary>
public readonly record struct BurstEvent(string Name,double Time,double From,double To,int Order);

/// <summary>展开 60 Hz 粒子回调，超出预算的事件保留诊断并跳过。两个发射器的预算独立。</summary>
public static class BurstSchedule
{
    /// <summary>依次处理两侧 pburst，按 GameMaker repeat 的取偶规则计算组数，每组两颗粒子。</summary>
    public static void Side(IEnumerable<BurstEvent> events,double end,Action<Diagnostic> report,Action<BurstEvent,int>? emit=null)
    {
        int particles=0;
        foreach(var e in events)
        {
            if(e.Time>end || e.To<=0)continue;
            double groups=Math.Round(e.To,MidpointRounding.ToEven);
            if(groups>4096 || particles+groups*2>100000)
            {
                report(new("particles",e.Order+1,"Side burst exceeds 4096 groups/event or 100000 particles/session; callback skipped.",true));
                continue;
            }
            particles+=(int)groups*2;
            emit?.Invoke(e,(int)groups);
        }
    }

    /// <summary>展开按拍及源顺序排列的 plaudite_pburst，包括并存的重复倒计时；emit 为空时仅校验预算。</summary>
    public static void Plaudite(IEnumerable<BurstEvent> ordered,double end,Action<Diagnostic> report,Action<double,int,uint>? emit=null)
    {
        int particles=0;
        bool reported=false;
        void Apply(double time,double amount,uint seed)
        {
            double groups=Math.Ceiling(amount);
            if(groups>4096 || particles+groups*2>100000)
            {
                if(!reported)report(new("particles",0,"Particle burst budget exceeded (4096 groups/event or 100000 particles/session); excess emissions omitted.",true));
                reported=true;
                return;
            }
            particles+=(int)groups*2;
            emit?.Invoke(time,(int)groups,seed);
        }
        var repeat=new List<BurstEvent>();
        foreach(var e in ordered)
        {
            if(e.From>0)repeat.Add(e);
            else if(e.Time<=end && e.To>0)Apply(e.Time,e.To,unchecked((uint)e.Order*3079));
        }
        if(repeat.Count==0)return;
        int cursor=0;
        var active=new List<BurstEvent>();
        double countdown=-.01;
        for(int tick=0;tick<=Math.Ceiling(end*60);tick++)
        {
            double time=tick/60d;
            foreach(var e in active)
            {
                double progress=e.To<=0?1:Math.Clamp((time-e.Time)*1000/e.To,0,1);
                countdown=e.To+(-.01-e.To)*progress;
            }
            active.RemoveAll(e=>time>=e.Time+Math.Max(0,e.To)/1000);
            while(cursor<repeat.Count && repeat[cursor].Time<=time)active.Add(repeat[cursor++]);
            if(countdown>=.5)Apply(time,1,unchecked((uint)tick*1031+93017));
        }
    }
}
