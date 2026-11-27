using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Mpf;

/// <summary>解析轨道及回调函数的 MPF 参数，使用谱面起始拍所在 BPM 计算持续时间。一个实例限一条模拟线程。</summary>
public sealed class MpfModCommands
{
    readonly IBeatClock clock;
    readonly int proxyCount;
    readonly MpfSchedule schedule;
    readonly Action<string, int, double> write;
    readonly Func<string, int, double, double> read;
    readonly Action<double>? extend;
    readonly bool beatQueue;

    /// <summary>write/read 操作宿主保存的采样历史或实时写入。extend 在离线烘焙中延长尾部；beatQueue 为 true 时按拍及注册次序触发延迟 set。</summary>
    public MpfModCommands(IBeatClock clock, int proxyCount, MpfSchedule schedule, Action<string, int, double> write,
        Func<string, int, double, double> read, bool beatQueue, Action<double>? extend = null)
    {
        this.clock = clock;
        this.proxyCount = proxyCount;
        this.schedule = schedule;
        this.write = write;
        this.read = read;
        this.beatQueue = beatQueue;
        this.extend = extend;
    }

    static double Number(object? value) => value is double d && double.IsFinite(d) ? d :
        throw new InvalidDataException("TypeError: numeric argument required.");
    static string Name(object? value) => value is string { Length: > 0 and <= 128 } name ? name :
        throw new InvalidDataException("TypeError: nonempty string argument required.");
    int Proxy(object?[] args, int index)
    {
        if (index >= args.Length) return -1;
        double value = Number(args[index]);
        if (value < -1 || value >= proxyCount || value != Math.Truncate(value))
            throw new InvalidDataException("IndexError: proxy must be -1 or within the declared proxy count.");
        return (int)value;
    }

    /// <summary>处理 register/get/set、延迟写入、tween 和回调。非轨道函数返回 false，由调用者分派。</summary>
    public bool TryInvoke(string name, object?[] args, MpfFrame frame, out double result)
    {
        result = 0;
        void Arity(int min, int max)
        {
            if (args.Length < min || args.Length > max) throw new InvalidDataException("TypeError: wrong argument count for " + name);
        }
        switch (name)
        {
            case "register_mod":
                Arity(2, 2);
                if (frame.Phase != "init") throw new InvalidDataException("PermissionError: register_mod is Init only.");
                write(Name(args[0]), -1, Number(args[1]));
                return true;
            case "get_mod_val":
                Arity(1, 2);
                result = read(Name(args[0]), Proxy(args, 1), frame.Seconds);
                return true;
            case "set_mod_val":
                Arity(2, 3);
                write(Name(args[0]), Proxy(args, 2), Number(args[1]));
                return true;
            case "set_mod_val_at":
                Arity(3, 4);
                string mod = Name(args[0]);
                double beat = Number(args[1]), time = clock.Time(beat), value = Number(args[2]);
                int proxy = Proxy(args, 3);
                if (beatQueue) schedule.SetAtBeat(mod, proxy, beat, value);
                else schedule.SetAtTime(mod, proxy, time, value);
                extend?.Invoke(time);
                return true;
            case "tween_mod_val":
            case "tween_mod_val_at":
                {
                    int offset = name == "tween_mod_val" ? 0 : 1;
                    Arity(5 + offset, 6 + offset);
                    double at = offset == 0 ? frame.Beat : Number(args[1]);
                    double start = clock.Time(at), end = start + Math.Max(0, Number(args[1 + offset])) * 60 / clock.BpmAtBeat(at);
                    string easing = Name(args[2 + offset]);
                    if (!Easings.IsKnown(easing)) throw new InvalidDataException("NameError: unknown easing '" + easing + "'.");
                    schedule.Tween(Name(args[0]), Proxy(args, 5 + offset), start, end, easing, Number(args[3 + offset]), Number(args[4 + offset]), frame.Seconds);
                    extend?.Invoke(Math.Max(start, end));
                    return true;
                }
            case "call_callback_mod":
            case "call_callback_mod_at":
                {
                    int offset = name == "call_callback_mod" ? 0 : 1;
                    Arity(4 + offset, 4 + offset);
                    double at = offset == 0 ? frame.Beat : Number(args[1]);
                    double start = clock.Time(at), duration = Number(args[1 + offset]) * 60 / clock.BpmAtBeat(at);
                    schedule.Callback(Name(args[0]), start, duration, Number(args[2 + offset]), Number(args[3 + offset]));
                    extend?.Invoke(start);
                    return true;
                }
            default: return false;
        }
    }
}
