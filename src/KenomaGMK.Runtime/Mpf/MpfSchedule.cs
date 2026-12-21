namespace KenomaGMK.Runtime.Mpf;

/// <summary>同一 tick 内可写同一通道。Registration 按注册先后，Activation 按激活先后。</summary>
public enum MpfWriteOrder { Registration, Activation }

/// <summary>延迟触发的脚本回调。开始、时长均以秒计，Order 是注册序号。</summary>
public readonly record struct MpfCallback(string Name, double Start, double Duration, double From, double To, int Order);

/// <summary>脚本、延迟写入及激活 tween 的单线程队列。Advance 只在 60 Hz 脚本阶段之后调用。</summary>
public sealed class MpfSchedule
{
    enum Kind { Set, Tween, Callback }
    readonly record struct Entry(Kind Kind, string Name, int Proxy, double Start, double End,
        double From, double To, string Ease, double Registered, int Order);

    readonly PriorityQueue<Entry, (double Time, int Order)> seconds = new();
    readonly PriorityQueue<Entry, (double Beat, int Order)> beats = new();
    readonly List<Entry> dueBeats = [], active = [];
    readonly MpfWriteOrder tweenOrder;
    readonly double epsilon;
    readonly bool limitTotal;
    readonly Func<string, double, double> ease;
    readonly Action<string, int, double, double?> write;
    readonly Action<MpfCallback>? callback;
    // Offline playback exposes only callbacks whose effects it can reconstruct.
    // Reject unsupported names while the registering script is still identifiable.
    internal Predicate<string>? AcceptCallback { get; init; }
    int nextOrder;

    /// <summary>write 接收名称、代理、值和 tween 注册秒数（直接写入传 null）。limitTotal 在整个采样周期限制十万项，否则仅限制未完成项。epsilon 是秒队列的浮点边界容差。</summary>
    public MpfSchedule(MpfWriteOrder tweenOrder, double epsilon, bool limitTotal,
        Func<string, double, double> ease, Action<string, int, double, double?> write, Action<MpfCallback>? callback = null)
    {
        if (tweenOrder is not (MpfWriteOrder.Registration or MpfWriteOrder.Activation)) throw new ArgumentOutOfRangeException(nameof(tweenOrder));
        if (epsilon < 0 || !double.IsFinite(epsilon)) throw new ArgumentOutOfRangeException(nameof(epsilon));
        this.tweenOrder = tweenOrder;
        this.epsilon = epsilon;
        this.limitTotal = limitTotal;
        this.ease = ease ?? throw new ArgumentNullException(nameof(ease));
        this.write = write ?? throw new ArgumentNullException(nameof(write));
        this.callback = callback;
    }

    int Register()
    {
        int used = limitTotal ? nextOrder : seconds.Count + beats.Count + active.Count;
        if (used >= 100_000) throw new InvalidDataException("Too many scheduled MPF events.");
        return checked(nextOrder++);
    }

    /// <summary>清空所有注册项、延迟写入与活动 tween，恢复初始排序。</summary>
    public void Reset()
    {
        seconds.Clear();
        beats.Clear();
        dueBeats.Clear();
        active.Clear();
        nextOrder = 0;
    }

    /// <summary>在指定拍到达后写入。由于同一 tick 跨过多个拍位置，到期项按原注册序号写入。</summary>
    public void SetAtBeat(string name, int proxy, double beat, double value)
    {
        if (!double.IsFinite(beat) || !double.IsFinite(value))
            throw new InvalidDataException("Non-finite MPF schedule value.");
        int order = Register();
        beats.Enqueue(new(Kind.Set, name, proxy, 0, 0, 0, value, "", 0, order), (beat, order));
    }

    /// <summary>在指定秒数到达后写入。多个到期事件按目标时间、注册序号排序。</summary>
    public void SetAtTime(string name, int proxy, double time, double value)
    {
        if (!double.IsFinite(time) || !double.IsFinite(value))
            throw new InvalidDataException("Non-finite MPF schedule value.");
        int order = Register();
        seconds.Enqueue(new(Kind.Set, name, proxy, time, time, 0, value, "", 0, order), (time, order));
    }

    /// <summary>按秒注册渐变。registered 是脚本调用时刻，用于宿主处理与原版轨道的覆盖关系。</summary>
    public void Tween(string name, int proxy, double start, double end, string easing, double from, double to, double registered)
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || !double.IsFinite(from) || !double.IsFinite(to) || !double.IsFinite(registered))
            throw new InvalidDataException("Non-finite MPF schedule value.");
        int order = Register();
        seconds.Enqueue(new(Kind.Tween, name, proxy, start, end, from, to, easing, registered, order), (start, order));
    }

    /// <summary>在指定秒数分派回调；未提供接收器时显式拒绝。</summary>
    public void Callback(string name, double start, double duration, double from, double to)
    {
        if (!double.IsFinite(start) || !double.IsFinite(duration) || !double.IsFinite(from) || !double.IsFinite(to))
            throw new InvalidDataException("Non-finite MPF schedule value.");
        if (callback == null) throw new NotSupportedException("MPF callback receiver is unavailable.");
        if (AcceptCallback?.Invoke(name) == false) throw new NotSupportedException("MPF callback unavailable: " + name);
        int order = Register();
        seconds.Enqueue(new(Kind.Callback, name, -1, start, duration, from, to, "", 0, order), (start, order));
    }

    /// <summary>应用当前 tick 到期的命令，再对活动渐变采样。单次零时长渐变直接写入终值。</summary>
    public void Advance(double time, double beat)
    {
        if (!double.IsFinite(time) || !double.IsFinite(beat))
            throw new InvalidDataException("Non-finite MPF schedule value.");
        dueBeats.Clear();
        while (beats.TryPeek(out _, out var bp) && bp.Beat <= beat + 1e-8)
            dueBeats.Add(beats.Dequeue());
        dueBeats.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        foreach (var set in dueBeats) write(set.Name, set.Proxy, set.To, null);

        bool reorder = false;
        while (seconds.TryPeek(out var item, out var priority) && priority.Time <= time + epsilon)
        {
            seconds.Dequeue();
            switch (item.Kind)
            {
                case Kind.Set: write(item.Name, item.Proxy, item.To, null); break;
                case Kind.Callback: callback!(new(item.Name, item.Start, item.End, item.From, item.To, item.Order)); break;
                case Kind.Tween:
                    // 后注册但先激活的 tween，可能排在一条已激活轨道之后。仅注册顺序模式需要插回原位。
                    reorder |= tweenOrder == MpfWriteOrder.Registration && active.Count > 0 && active[^1].Order > item.Order;
                    active.Add(item);
                    break;
            }
        }
        if (reorder) active.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        int keep = 0;
        for (int i = 0; i < active.Count; i++)
        {
            var item = active[i];
            double progress = item.End <= item.Start ? 1 : Math.Clamp((time - item.Start) / (item.End - item.Start), 0, 1);
            write(item.Name, item.Proxy, item.From + (item.To - item.From) * ease(item.Ease, progress), item.Registered);
            if (progress < 1) active[keep++] = item;
        }
        active.RemoveRange(keep, active.Count - keep);
    }
}
