using KenomaGMK.Core;
using KenomaGMK.Runtime.Timeline;

/// <summary>综合覆盖配置门控、特殊回调优先级、BPM 与冻结点的排序。</summary>
internal static class CustomTimelineChecks
{
    internal static void Run()
    {
        var chart=new Chart{ObjectName="obj_custom_gimmick"};
        void Add(string name,double beat,double duration,double from,double to,string ease="linear",int proxy=-1) =>
            chart.Mods.Add(new(beat,duration,ease,from,to,name,proxy,chart.Mods.Count));
        Add("freeze",1,4,1,0,"bad",8);
        Add("freeze",2,1,0,1);
        Add("sc_firework_color",1,0,255,573613);
        Add("sc_firework",2,0,1,40);
        Add("df_sideline2",1,0,0,3,"bad",3);
        Add("lr_sides_red",2,0,0,1);
        Add("slash_anycol",3,1,0,1);
        Add("set_resolution",0,0,0,10);
        Add("changeskin",0,0,0,2);
        Add("foo",1,0,0,1,"bad");
        Add("badproxy",1,0,0,1,"linear",1);
        var bpm=new BpmMap(chart,120,0);
        var timeline=new CustomTimeline(chart.Mods,bpm,1,3,1,(key,fallback)=>fallback,chart.Diagnostics.Add);
        if(timeline.Get("freeze",.5)!=500 || timeline.Get("freeze",1)!=0 || timeline.Get("freeze",1.5)!=1000 ||
            timeline.Get("freeze",2.5)!=0 || timeline.Get("freeze",.5)!=500)
            throw new InvalidDataException("freeze 边界错误。");
        if(timeline.Callbacks.Count!=2 || timeline.Callbacks[0].SourceOrder!=4 || timeline.SlashSpans.Single().TickCount!=30)
            throw new InvalidDataException("特殊回调顺序或持续时间错误。");
        if(timeline.NoOps.Single().Name!="changeskin" || chart.Diagnostics.Count!=2 ||
            timeline.Fireworks.Single().Burst!=1.5 || timeline.End!=3.5 || timeline.Resolutions.Single().Scale!=8 ||
            timeline.Get("scfw_star_col",1)!=16711680 || timeline.Get("scfw_burst_col",1)!=16777215)
            throw new InvalidDataException("自制协议特殊事件错误。");
        Add("slash_anycol_new",0,0,3,0xff0000);
        Add("df_grid_col",0,4,0,0xff0000);
        Add("cosp",0,0,2,2);
        Add("sinp",0,0,3,3);
        Add("fx_inv",0,0,.4,.4);
        Add("lr_slash_col",0,0,0,0xff0000);
        Add("lr_slash",1,0,1,573613);
        Add("lr_slash_close_time",0,0,2,2);
        Add("slash_anycol_close_time",0,0,2,2);
        Add("slash_anycol_close_time",5,0,.2,.2);
        var map = new GimmickTimeline(chart, new() { Duration = 10, BaseBpm = 120 });
        var shader = KenomaGMK.Runtime.Effects.FrameBinding.EvaluateCustomMain(1, n => map.Get(n,1));
        if (shader.Uniforms["cosm"][1]!=2 || shader.Uniforms["sinm"][1]!=3 || shader.Uniforms["fx_inv"][0]!=.4)
            throw new Exception("CGMK independent wave periods or inversion");
        var lines = new List<KenomaGMK.Graphics.Scene.NativeLineCommand>();
        CustomGimmickEmitter.AppendSlashes(.1, map.Callbacks, map.SlashSpans, _ => 0xffffff, lines);
        if (lines.Count != 3 || lines.Any(l => l.ColorBgr != 255) || map.Get("df_grid_col",.1)!=0xff0000)
            throw new Exception("CGMK batch slash or instantaneous grid color");
        lines.Clear();
        CustomGimmickEmitter.AppendSlashes(3, map.Callbacks, map.SlashSpans, _ => 0xffffff, lines,
            closeTime: t => map.Get("slash_anycol_close_time", t), lookback: map.SlashLookback);
        if (lines.Count!=30 || lines[0].Width!=.75f) throw new Exception("Slash lifetime not latched at birth");
        lines.Clear();
        int order = 0;
        NativeLorelei.AppendLines(map.LoreleiSlashes,0,1,2,lines,ref order,t => map.Get("lr_slash_close_time",t));
        if (lines.Count!=1 || lines[0].Width!=.75f || map.LoreleiSlashes.Single().Color!=255)
            throw new Exception("CGMK LR close time or RGB conversion");
        lines.Clear();
        CustomGimmickEmitter.AppendSlashes(map, 3, lines);
        if (lines.Count != 30 || lines[0].Width != .75f) throw new Exception("Shared custom slash lifetime");
        lines.Clear();
        CustomGimmickEmitter.AppendLoreleiSlashes(map, 2, lines);
        if (lines.Count != 1 || lines[0].Width != .75f) throw new Exception("Shared Lorelei slash lifetime");
        var gridSprites = new List<KenomaGMK.Graphics.Scene.NativeSpriteCommand>();
        CustomGimmickEmitter.AppendGrid(map, .6, false, gridSprites, []);
        CustomGimmickEmitter.AppendGridFlashes(map, .6, false, gridSprites);
        if (gridSprites.Count != 0) throw new Exception("Disabled DF grid emitted commands");
        CustomGimmickEmitter.AppendGridFlashes(map, .6, true, gridSprites);
        if (gridSprites.Count != 2) throw new Exception("Expected two DF flash sidelines");
        gridSprites.Clear();
        CustomGimmickEmitter.AppendLoreleiSides(map, 1.1, gridSprites);
        if (gridSprites.Count != 2) throw new Exception("Expected two Lorelei sides");
        gridSprites.Clear();
        CustomGimmickEmitter.AppendLoreleiSides(map, 1.5, gridSprites);
        if (gridSprites.Count != 0) throw new Exception("Expired Lorelei sides");
        var speedChart = new Chart { ObjectName = "obj_custom_gimmick" };
        void Speed(double beat, double duration, double from, double to, string name) =>
            speedChart.Mods.Add(new(beat,duration,"linear",from,to,name,-1,speedChart.Mods.Count));
        Speed(0,0,0,7,"scrollspeed");
        Speed(1,5,99,100,"reset_scrollspeed");
        Speed(1.5,0,8,8,"scrollspeed");
        Speed(2,2,573613,10,"scrollspeed");
        Speed(2,0,0,0,"reset_scrollspeed"); // callback precedes the same-beat tween
        Speed(3,0,0,0,"reset_scrollspeed"); // does not cancel the active tween
        Speed(5,0,0,0,"!reset_scrollspeed");
        var speedMap = new GimmickTimeline(speedChart,new() { BaseBpm=60,ScrollSpeed=4,Duration=5 });
        foreach (double speed in new[] { 4d, 2.6 })
        {
            speedMap.SetScrollSpeed(speed);
            foreach (var (time,expected) in new[] { (0d,7d),(1,speed),(2,speed),(3,(speed+10)/2),(5,10),(1.25,speed) })
                if (Math.Abs(speedMap.Get("scrollspeed",time)-expected)>1e-9) throw new Exception("reset_scrollspeed seek/live speed");
        }
        if (speedChart.Diagnostics.Any(d=>d.Message.Contains("Unsupported mod")) ||
            !ModWeights.TryWeight("reset_scrollspeed",out var weight) || weight!=0)
            throw new Exception("reset_scrollspeed registration");
        var emissions=new List<(double Time,int Groups)>();
        var issues=new List<Diagnostic>();
        KenomaGMK.Runtime.Particles.BurstSchedule.Plaudite(
            [new("plaudite_pburst",0,0,.5,0),new("plaudite_pburst",0,1,50,1),new("plaudite_pburst",1,0,100001,2)],
            2,issues.Add,(time,groups,_)=>emissions.Add((time,groups)));
        if(emissions.Count!=3 || emissions[0]!=(0d,1) || emissions[1]!=(1d/60,1) || emissions[2]!=(2d/60,1) || issues.Count!=1)
            throw new InvalidDataException("plaudite 倒计时或预算不一致。");
        KenomaGMK.Runtime.Particles.BurstSchedule.Side([new("pburstleft",0,0,.5,0),new("pburstright",0,0,1.5,1)],
            2,issues.Add,(e,groups)=>emissions.Add((e.Time,groups)));
        if(emissions[^2].Groups!=0 || emissions[^1].Groups!=2)throw new InvalidDataException("侧边爆发 repeat 须按偶数舍入。");
        Console.WriteLine("PASS 自制轨道编译、回调顺序、烟花、分辨率及诊断");
    }
}
