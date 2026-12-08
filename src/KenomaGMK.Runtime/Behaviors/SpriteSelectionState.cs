using KenomaGMK.Core;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>在缓动与时间跳转之间保留最近一次有效的离散精灵选择。</summary>
public sealed class SpriteSelectionState
{
    readonly List<(double Time, int Index)> choices = [(double.NegativeInfinity, 0)];

    public SpriteSelectionState(GimmickTimeline timeline, string mod, int count)
    {
        int index = 0;
        for (int tick = 0; tick <= Math.Ceiling(Math.Min(3600, timeline.End) * 60); tick++)
        {
            double time = tick / 60.0, value = timeline.Get(mod, time);
            if (value >= 0 && value < count && value == Math.Truncate(value) && (int)value != index)
                choices.Add((time, index = (int)value));
        }
    }

    public int At(double time) => choices[Math.Max(0, SortedSearch.UpperBound(choices, time, static c => c.Time) - 1)].Index;
}
