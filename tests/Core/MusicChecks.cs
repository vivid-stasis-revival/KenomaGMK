using KenomaGMK.Core;

/// <summary>按 KG 实际公开的音乐控制规则验证跳转、一次性重放及禁用开关。</summary>
internal static class MusicChecks
{
    internal static void Run()
    {
        var chart = new Chart();
        chart.Mods.Add(new(0,0,"linear",0,.5,"!playspeed",-1,0));
        chart.Mods.Add(new(0,0,"linear",0,.5,"playspeed",-1,1));
        chart.Mods.Add(new(4,0,"linear",1,1,"jumpto_s",-1,1));
        var bpm = new BpmMap(chart,120,0);
        var music = new ChartPlaybackMap(chart,bpm,true);
        var route = music.Route(0,3);
        if (music.RateAt(0) != .5 || route.Duration != 8 || route.ChartAt(4) != 1 || route.ChartAt(8) != 3)
            throw new Exception("音乐路线的回跳应只执行一次。");
        if (new ChartPlaybackMap(chart,bpm,false).Duration(0,3) != 3)
            throw new Exception("未启用音乐控制时应按原速播放。");
    }
}
