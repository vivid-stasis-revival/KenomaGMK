using KenomaGMK.Core;

/// <summary>按 KG 实际公开的音乐控制规则验证跳转、一次性重放及禁用开关。</summary>
internal static class MusicChecks
{
    internal static void Run()
    {
        var clock = new RoomFxClock([new(4, 4.25), new(5, 5.75), new(6, 5.75)]);
        if (clock.At(3)!=3.25 || clock.At(4.5)!=5 || clock.At(5.5)!=5.75 || clock.At(7)!=6.75 ||
            new RoomFxClock(null).At(12)!=12 || new RoomFxClock([new(1, .5)]).At(2)!=1.5)
            throw new Exception("Room clock capture, interpolation or extrapolation failed.");
        try { _ = new RoomFxClock([new(1, 0), new(1, 1)]); throw new Exception("Duplicate time accepted."); }
        catch (InvalidDataException) { }
        var chart = new Chart();
        chart.Mods.Add(new(0,0,"linear",0,.5,"!playspeed",-1,0));
        chart.Mods.Add(new(0,0,"linear",0,.5,"playspeed",-1,1));
        chart.Mods.Add(new(4,0,"linear",1,1,"jumpto_s",-1,1));
        var bpm = new BpmMap(chart,120,0);
        var music = new ChartPlaybackMap(chart,bpm,true);
        var route = music.Route(0,3);
        if (music.RateAt(0) != .5 || route.Duration != 8 || route.ChartAt(4) != 1 || route.ChartAt(8) != 3)
            throw new Exception("音乐路线的回跳应只执行一次。");
        if (route.RoomSeconds(4)!=4 || route.RoomSeconds(5)!=5 || music.Route(1,3).RoomSeconds(.25)!=2.25)
            throw new Exception("Room clock must advance through jumps and respect partial export origin.");
        if (new ChartPlaybackMap(chart,bpm,false).Duration(0,3) != 3)
            throw new Exception("未启用音乐控制时应按原速播放。");
    }
}
