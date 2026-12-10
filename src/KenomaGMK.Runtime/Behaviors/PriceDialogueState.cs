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

    public static (double[] Fruits, double Banana) GeneratePrices(ref uint seed)
    {
        var fruits = new double[4];
        for (int i = 0; i < 4; i++)
            fruits[i] = (ParticleMotion.Hash(seed++) >= .5 ? 2 : 6) + ParticleMotion.Hash(seed++) * 2.99;
        double banana = (ParticleMotion.Hash(seed++) >= .5 ? 5 : 9) + ParticleMotion.Hash(seed++) * .99;
        return (fruits, banana);
    }

    public PriceDialogueState(GimmickTimeline timeline, Chart chart, int dialogueCount)
    {
        uint seed = 0xAF2024;
        var (fruits, banana) = GeneratePrices(ref seed);
        Fruits = fruits;
        Banana = banana;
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

    public static (double Y, double Alpha) FallingPricePose(
        double fallingTimeMs, double timeMs, double offsetAndVisualMs, double beat,
        double noteAlignment, double bpm, Func<string, double> mod)
    {
        double distance = fallingTimeMs - timeMs + offsetAndVisualMs;
        double scroll = mod("scrollspeed") * mod("velocity"), bps = bpm / 60;
        double y = NoteMovement.CustomPosition(distance, beat, 0, scroll, mod("yoffset"), mod("driven"), bps,
            mod("wave"), mod("boost_time"), mod("boost_distance"), 0, 0).Y - 7 * noteAlignment;
        double target = NoteMovement.TargetY(mod("driven"), bps, scroll);
        return (y - 10, y < target ? Math.Clamp((target - y) / 30, 0, 1) : 0);
    }

    public static (double Y, double Alpha) FallingPricePose(GimmickTimeline timeline, double visualDelayMs, double noteAlignment, double time)
    {
        double beat = timeline.Bpm.Beat(time);
        return FallingPricePose(
            timeline.Native?.Data?.Behavior("price-dialogue")?.Number("fallingTimeMs", 239046) ?? 239046,
            time * 1000, visualDelayMs, beat, noteAlignment, timeline.Bpm.BpmAtBeat(beat),
            name => timeline.Get(name, time));
    }
}
