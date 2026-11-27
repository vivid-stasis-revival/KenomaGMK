namespace KenomaGMK.Runtime.Events;

/// <summary>按“销毁信号 → 被销毁的通道”整理已发生事件。不依赖上次查询，可用于回退及离线逐帧重放。</summary>
public struct CallbackCancellation
{
    private Dictionary<string,(double Time,int Order)>? latest;

    /// <summary>注册一次有效信号。time 与查询必须使用相同的时间单位，order 用于区分同一时刻的声明顺序。</summary>
    public void Record(string signal, double time, int order, IReadOnlyDictionary<string,string[]> cancels)
    {
        if (!cancels.TryGetValue(signal,out var targets)) return;
        latest ??= new(StringComparer.Ordinal);
        foreach (string target in targets)
            if (!latest.TryGetValue(target,out var previous) || previous.Time < time || previous.Time == time && previous.Order < order)
                latest[target] = (time,order);
    }

    /// <summary>仅销毁该信号之前已生成的实例，同刻稍后生成的新实例继续显示。</summary>
    public readonly bool IsCancelled(string channel,double birth,int order) => latest != null &&
        latest.TryGetValue(channel,out var end) && (birth < end.Time || birth == end.Time && order < end.Order);
}
