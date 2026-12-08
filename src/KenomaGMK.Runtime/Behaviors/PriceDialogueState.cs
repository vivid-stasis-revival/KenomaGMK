using System.Globalization;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>重建 2024 年 4 月版本的价格状态，对话正文仅在刷新事件发生时重新选择。</summary>
public sealed class PriceDialogueState
{
    public IReadOnlyList<double> Fruits { get; }
    public double Banana { get; }
    readonly List<(double Time, int? Index)> refreshes = [];

    public PriceDialogueState(GimmickTimeline timeline, Chart chart, int dialogueCount)
    {
        uint seed = 0xAF2024;
        double Random() => ParticleMotion.Hash(seed++);
        Fruits = Enumerable.Range(0, 4).Select(_ => (Random() >= .5 ? 2 : 6) + Random() * 2.99).ToArray();
        Banana = (Random() >= .5 ? 5 : 9) + Random() * .99;
        foreach (var callback in timeline.Callbacks.Where(c => c.Name == "refreshdialogue"))
        {
            double selected = timeline.Get("dialogue_id", callback.Time);
            int? index = Index(selected, dialogueCount);
            refreshes.Add((callback.Time, index));
            if (index == null) chart.Diagnostics.Add(new("native-multigrode", 0, "refreshdialogue selected an out-of-range source dialogue ID.", true));
        }
    }

    public int? BodyIndexAt(double time)
    {
        int index = SortedSearch.UpperBound(refreshes, time, static r => r.Time) - 1;
        return index < 0 ? null : refreshes[index].Index;
    }

    public static int? Index(double value, int count) => double.IsFinite(value) && value >= 0 && value < count ? (int)value : null;
    public static string Format(double price) => price.ToString("0.00", CultureInfo.InvariantCulture);
    public double FallingPrice(int lane) => lane == 1 ? Banana : Fruits[lane];

    public static (double Y, double Alpha) FallingPricePose(GimmickTimeline timeline, double visualDelayMs, double noteAlignment, double time)
    {
        double M(string name) => timeline.Get(name, time);
        double distance = (timeline.Native?.Data?.Behavior("price-dialogue")?.Number("fallingTimeMs", 239046) ?? 239046) - time * 1000 + visualDelayMs;
        double scroll = M("scrollspeed") * M("velocity"), bps = timeline.Bpm.BpmAtBeat(timeline.Bpm.Beat(time)) / 60;
        double y = NoteMovement.YFromScroll(distance, M("yoffset"), M("driven"), bps, scroll, M("wave"));
        double boost = M("boost_distance"), boostTime = M("boost_time");
        if (boost != 0) y += -boost + (distance < boostTime && boostTime > 0 ? boost * Math.Pow((boostTime - distance) / boostTime, 3) : 0);
        y -= 7 * noteAlignment;
        double target = 144 - M("driven") * bps * scroll * 22;
        return (y - 10, y < target ? Math.Clamp((target - y) / 30, 0, 1) : 0);
    }
}
