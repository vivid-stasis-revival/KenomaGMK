namespace KenomaGMK.Runtime.Events;

/// <summary>回调隐式写入的进度。完成后，仍在进行或更晚开始的显式轨道可以覆盖此值。</summary>
public readonly record struct CallbackFade(double Progress, double Completion, bool Completed)
{
    /// <summary>按秒判断当前显式轨道是否覆盖渐变末值。结束于完成时刻的旧轨道不覆盖。</summary>
    public bool YieldsTo(double now, double start, double duration) =>
        Completed && start <= now && (start >= Completion || start + duration > Completion);

    /// <summary>根据首次触发与完成前最后一次有效重启时间（秒）求归一化进度。无触发时传入正无穷。</summary>
    public static CallbackFade Evaluate(double now, double first, double latest, double duration, bool restart)
    {
        if (double.IsPositiveInfinity(first) || now < first) return new(0, double.PositiveInfinity, false);
        double completion = first + duration;
        if (duration <= 0) return new(1, completion, true);
        double start = restart ? latest : first;
        return new(Math.Clamp((Math.Min(now, completion) - start) / duration, 0, 1), completion, now >= completion);
    }

    /// <summary>从按发生时间排序的回调表中二分查找重启时刻。所有时间均以秒计。</summary>
    public static CallbackFade Evaluate(double now, IReadOnlyList<double>? times, double duration, bool restart)
    {
        if (times == null || times.Count == 0)
            return Evaluate(now, double.PositiveInfinity, 0, duration, restart);
        double first = times[0], latest = first;
        if (restart && now >= first && duration > 0)
        {
            int left = 1, right = times.Count;
            while (left < right)
            {
                int mid = left + (right - left) / 2;
                if (times[mid] < first + duration && times[mid] <= now) left = mid + 1;
                else right = mid;
            }
            latest = times[left - 1];
        }
        return Evaluate(now, first, latest, duration, restart);
    }
}
