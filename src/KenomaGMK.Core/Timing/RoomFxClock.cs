namespace KenomaGMK.Core;

/// <summary>Room-clock reading paired with elapsed playback, not the (possibly repeated) song position.</summary>
public readonly record struct RoomFxSample(double PlaybackSeconds, double GmPTime);

/// <summary>Map playback to a captured runner clock. Outside the trace only the nearest phase is known.</summary>
public sealed class RoomFxClock
{
    readonly RoomFxSample[] samples;

    public RoomFxClock(RoomFxSample[]? trace)
    {
        samples = trace?.ToArray() ?? [];
        for (int i = 0; i < samples.Length; i++)
        {
            var p = samples[i];
            if (!double.IsFinite(p.PlaybackSeconds) || !double.IsFinite(p.GmPTime) ||
                i > 0 && (p.PlaybackSeconds <= samples[i-1].PlaybackSeconds || p.GmPTime < samples[i-1].GmPTime))
                throw new InvalidDataException("Room FX samples require increasing playback and nondecreasing gm_pTime.");
        }
    }

    public double At(double playback)
    {
        if (samples.Length == 0) return playback;
        int lo = 0, hi = samples.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (samples[mid].PlaybackSeconds <= playback) lo = mid + 1;
            else hi = mid;
        }
        var left = samples[Math.Max(0, lo - 1)];
        double delta = playback - left.PlaybackSeconds;
        if (lo == 0 || lo == samples.Length) return left.GmPTime + delta;
        var right = samples[lo];
        return left.GmPTime + delta / (right.PlaybackSeconds - left.PlaybackSeconds) * (right.GmPTime - left.GmPTime);
    }
}
