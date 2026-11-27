using KenomaGMK.Runtime.Timeline;

/// <summary>同刻优先级、离散开关、继承端点及 freeze 的时刻单位。</summary>
internal static class BaseTrackChecks
{
    internal static void Run()
    {
        var track = new List<ModSegment>();
        double Read(double time) => ModSegment.Sample(track,time,3,static s=>s.Time,static s=>s);
        track.Add(ModSegment.Resolve("scrollspeed",1,2,573613,7,"linear",Read(1)));
        track.Add(ModSegment.Resolve("scrollspeed",2,2,573613,9,"linear",Read(2)));
        if(Read(.5)!=3 || Read(2)!=5 || Read(3)!=7 || Read(8)!=9) throw new InvalidDataException("继承端点错误。");
        track.Add(ModSegment.Resolve("changeskin",2,3,0,4,"linear",Read(2)));
        if(Read(2)!=4 || track[^1].Duration!=0) throw new InvalidDataException("同刻离散轨道错误。");
        if(ModSegment.FreezeValue(1234,573613)!=1234 || ModSegment.FreezeValue(1234,0)!=0)
            throw new InvalidDataException("freeze 单位或哨兵错误。");
        if(ModDefaults.Initial("pra",0,5,true)!=0 || ModDefaults.Initial("pra",-1,5,true)!=1 ||
            ModDefaults.Initial("scfw_burst_col",-1,5,true)!=16777215 || ModDefaults.VisibleValue("fx_underwater",-1)!=.01)
            throw new InvalidDataException("Custom 和原生轨道初值错误。");
        Console.WriteLine("PASS 基础轨道、继承端点、离散开关和 freeze");
    }
}
