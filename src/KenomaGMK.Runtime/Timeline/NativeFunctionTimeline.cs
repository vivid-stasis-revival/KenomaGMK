using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>在 60 Hz 歌曲时钟上计算原版逐帧程序。区间结束后保留最后一次写入，后续谱面缓动可重新接管。固定随机种子使预览、跳转与导出一致。</summary>
public sealed class NativeFunctionTimeline
{
    sealed record Range(string Function, double Start, double End, int Order, GimmickFunctionProgram Program);
    readonly Dictionary<(string Name, int Proxy), List<Range>> outputs = [];
    readonly List<Range> toggles = [];
    readonly GimmickTimeline timeline;

    /// <summary>逐帧函数定义可选择的内核名称。</summary>
    public static string[] Kernels => NativeFunctionKernels.Names;

    /// <summary>检查对象是否声明了指定的逐帧函数程序。</summary>
    public static bool Supports(GimmickDefinition? definition, string function) => definition?.FunctionPrograms.ContainsKey(function) == true;

    NativeFunctionTimeline(NativeFunctionTimeline source, GimmickTimeline owner)
    {
        outputs = source.outputs;
        toggles = source.toggles;
        timeline = owner;
    }
    internal NativeFunctionTimeline ForkForRender(GimmickTimeline owner) => new(this, owner);

    /// <summary>将谱面内逐帧函数区间与已声明的内核绑定。</summary>
    public NativeFunctionTimeline(GimmickTimeline timeline, Chart chart, GimmickDefinition? definition = null)
    {
        this.timeline = timeline;
        definition ??= timeline.Native?.Data;
        for (int order = 0; order < chart.PerFrame.Count; order++)
        {
            var f = chart.PerFrame[order];
            if (definition == null || !definition.FunctionPrograms.TryGetValue(f.Function, out var program)) continue;
            void Add(int proxy, string names, double min = double.NegativeInfinity, double max = double.PositiveInfinity)
            {
                double start = Math.Max(f.StartBeat, min), end = Math.Min(f.EndBeat, max);
                if (start >= end || proxy >= chart.Proxies) return;
                var range = new Range(program.Kernel, timeline.Bpm.Time(start), timeline.Bpm.Time(end), order, program);
                foreach (string name in names.Split(' '))
                {
                    if (!outputs.TryGetValue((name, proxy), out var list)) outputs[(name, proxy)] = list = [];
                    list.Add(range);
                }
            }
            switch (program.Kernel)
            {
                case "orbit-primary": Add(0, "prx pry prrz"); break;
                case "orbit-secondary": Add(1, "prxb pryb prrzb"); break;
                case "orbit-quad": for (int p = 0; p < 4; p++) Add(p, "prx pry"); break;
                case "jitter-x": for (int p = 0; p < 8; p++) Add(p, "prxd"); break;
                case "orbit-perspective": for (int p = 0; p < 4; p++) Add(p, "prx pry przm przy prrz"); break;
                case "oscillate-flat":
                case "oscillate-perspective": for (int p = 0; p < 4; p++) Add(p, "prxc prrx prry prrzb"); break;
                case "swirl": for (int p = 0; p < 8; p++) Add(p, "prxc pryc prrzb"); break;
                case "toggle-x":
                    for (int p = 0; p < 4; p++) Add(p, "prxc");
                    toggles.Add(new(program.Kernel, timeline.Bpm.Time(f.StartBeat), timeline.Bpm.Time(f.EndBeat), order, program));
                    break;
                case "camera-jitter": Add(-1, "posx posy"); break;
                case "window-orbit": Add(-1, "tx2 ty2 tx3 ty3"); break;
                case "camera-twist":
                    Add(-1, "posx posy");
                    foreach (var window in program.Windows)
                    {
                        Add(-1, string.Join(" ", window.Outputs), window.Start, window.End);
                        if (window.Toggle && Math.Max(f.StartBeat, window.Start) < Math.Min(f.EndBeat, window.End))
                            toggles.Add(new(program.Kernel, timeline.Bpm.Time(Math.Max(f.StartBeat, window.Start)), timeline.Bpm.Time(Math.Min(f.EndBeat, window.End)), order, program));
                    }
                    break;
            }
        }
    }

    static long FirstTick(double time) => Math.Max(0, (long)Math.Floor(time * 60 + 1e-8) + 1);
    static long LastTick(double time) => (long)Math.Ceiling(time * 60 - 1e-8) - 1;

    /// <summary>尝试对当前区间、轨道和 proxy 求值并返回是否命中。</summary>
    public bool TryValue(string name, double time, int proxy, out double value)
    {
        value = 0;
        if (!outputs.TryGetValue((name, proxy), out var ranges) || !double.IsFinite(time)) return false;
        long now = (long)Math.Floor(time * 60 + 1e-8), selectedTick = long.MinValue;
        Range? selected = null;
        foreach (var range in ranges)
        {
            long tick = Math.Min(now, LastTick(range.End));
            if (tick < FirstTick(range.Start)) continue;
            if (tick > selectedTick || tick == selectedTick && range.Order >= (selected?.Order ?? -1))
            {
                selected = range;
                selectedTick = tick;
            }
        }
        if (selected == null) return false;
        double at = selectedTick / 60.0;
        if (timeline.NativeTrackWriteTime(name, proxy, now / 60.0) >= at - 1e-9) return false;
        double beat = timeline.Bpm.Beat(at), inputTime = selectedTick == 0 ? double.NegativeInfinity : (selectedTick - 1) / 60.0;
        double M(string mod, int p = -1) => timeline.NativeRawValue(mod, inputTime, p);
        if (NativeKernelEvaluator.TryEvaluateStatelessChannel(selected.Program, name, proxy, beat, M, out value))
            return double.IsFinite(value);
        switch (selected.Function)
        {
            case "toggle-x":
                value = M("spinradiusx") * ToggleSign(selectedTick, selected.Order, false);
                break;
            case "camera-twist" when name is "sina" or "flicker":
                double reset = timeline.NativeTrackWriteTime("flicker", -1, inputTime);
                double basis = timeline.NativeRawValue("flicker", reset);
                long after = double.IsNegativeInfinity(reset) ? -1 : (long)Math.Round(reset * 60);
                double toggle = basis * ToggleSign(selectedTick, selected.Order, name == "flicker", after);
                value = name == "flicker" ? toggle : .15 * toggle + .15 * Math.Cos(beat * 1.5);
                break;
            default: return false;
        }
        return double.IsFinite(value);
    }

    double ToggleSign(long tick, int order, bool includeCurrent, long after = -1)
    {
        long count = 0;
        foreach (var r in toggles)
        {
            long end = Math.Min(tick - 1, LastTick(r.End)), start = Math.Max(after + 1, FirstTick(r.Start));
            if (end >= start) count += end - start + 1;
            if (tick >= start && tick <= LastTick(r.End) && (r.Order < order || includeCurrent && r.Order == order)) count++;
        }
        return (count & 1) == 0 ? 1 : -1;
    }
}
