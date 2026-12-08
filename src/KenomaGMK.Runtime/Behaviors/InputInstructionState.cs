using KenomaGMK.Core;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>模拟原版 Step 轮询和复位；正在进行的缓动可以在下一 tick 再次写入正值。</summary>
public sealed class InputInstructionState
{
    public sealed record Change(double Time, double? BlipBirth);
    public List<Change> Changes { get; } = [];
    public double CoverDestroyedAt { get; private set; } = double.PositiveInfinity;

    public InputInstructionState(GimmickTimeline timeline, double duration)
    {
        IReadOnlyList<CustomTimeline.Segment> spawn = timeline.Tracks.TryGetValue(("sg_endblip", -1), out var s) ? s : [];
        IReadOnlyList<CustomTimeline.Segment> destroy = timeline.Tracks.TryGetValue(("sg_endblip_destroy", -1), out var d) ? d : [];
        int spawnIndex = -1, destroyIndex = -1;
        double? birth = null;
        static bool PositiveWrite(IReadOnlyList<CustomTimeline.Segment> track, double time, ref int cursor)
        {
            int before = cursor;
            while (cursor + 1 < track.Count && track[cursor + 1].Time <= time) cursor++;
            if (cursor < 0) return false;
            var value = track[cursor];
            bool written = before != cursor || value.Duration > 0 && time <= value.Time + value.Duration;
            return written && value.Value(time) > 0;
        }
        for (int tick = 0; tick <= Math.Ceiling(Math.Clamp(duration, 0, 3600) * 60); tick++)
        {
            double time = tick / 60.0;
            if (double.IsPositiveInfinity(CoverDestroyedAt) && timeline.Get("cover1", time) > 0) CoverDestroyedAt = time;
            bool spawned = PositiveWrite(spawn, time, ref spawnIndex);
            bool destroyed = PositiveWrite(destroy, time, ref destroyIndex);
            if (spawned) birth = time;
            if (destroyed) birth = null;
            if (spawned || destroyed) Changes.Add(new(time, birth));
        }
    }

    public double? BlipBirthAt(double time)
    {
        int index = SortedSearch.UpperBound(Changes, time, static c => c.Time) - 1;
        return index < 0 ? null : Changes[index].BlipBirth;
    }
}
