using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>在指定歌曲时刻或状态求取模拟桌面的窗口排列与变换。</summary>
public static class NativeDesktopState
{
    public sealed record Window(int Index, double X, double Y, double ScaleX, double ScaleY, double Angle);

    public static IReadOnlyList<Window> Windows(double beat, string difficulty, Func<string, double> mod)
    {
        double sx = mod("tz") * mod("tzx"), sy = mod("tz") * mod("tzy");
        if (sy > 0)
        {
            double factor = difficulty is "OPENING" or "MIDDLE" ? .625 : 1.25;
            sx = 1 - (1 - sx) * factor;
            sy = 1 - (1 - sy) * factor;
        }
        double x = 160 + (mod("tx") + mod("tx2") + mod("tx3") + mod("txj")) * .375;
        double y = 90 + (mod("ty") + mod("ty2") + mod("ty3") + mod("tyj")) * .375;
        double angle = mod("trz") + mod("trz2");
        var result = new List<Window>();
        foreach (int index in new[] { 2, 1, 3, 4, 5 })
        {
            if (mod("hid" + index) != 0 || index != 1 && beat <= 10) continue;
            double dx = index == 2 ? -mod("tspl") : index == 3 ? mod("tspl") : index == 4 ? -mod("sepx") : index == 5 ? mod("sepx") : 0;
            double dy = index == 2 ? -mod("sepy") : index == 3 ? mod("sepy") : 0;
            result.Add(new(index, x + dx * .375, y + dy * .375, sx, sy, angle));
        }
        return result;
    }

    public static IReadOnlyList<Window> Windows(GimmickTimeline timeline, double time) =>
        Windows(timeline.Bpm.Beat(time), timeline.Difficulty, name => timeline.Get(name, time));
}
