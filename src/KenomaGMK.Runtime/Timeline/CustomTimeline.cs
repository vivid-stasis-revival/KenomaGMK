using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>obj_custom_gimmick 的 VSM/VSB 轨道编译结果。委托公共 <see cref="TimelineCompiler"/> 构建。</summary>
public sealed class CustomTimeline
{
    /// <summary>已解析的片段及其在输入事件序列中的原始位置，用于编辑器重算继承的流速。</summary>
    public sealed record Segment(ModSegment Data, int SourceIndex, ModEvent? Source = null)
    {
        public double Time => Data.Time;
        public double Duration => Data.Duration;
        public double From => Data.From;
        public double To => Data.To;
        public string Ease => Data.Ease;
        public double Value(double time) => Data.At(time);
    }
    /// <summary>已触发的离散指令。Index 保留所有回调与斩击区间的全局顺序。</summary>
    public readonly record struct Callback(double Time, string Name, double Value, int Index, int SourceOrder = -1)
    {
        public int Repeat { get; init; } = 1;
    }
    /// <summary>以 60 Hz 重复绘制的斩击区间。</summary>
    public readonly record struct SlashSpan(double Start, double End, int TickCount, int Index);
    /// <summary>Lorelei 批次在指定秒数采样调用时的颜色和次数。</summary>
    public readonly record struct LoreleiSlash(double Time, int Count, double Color, int Index);
    /// <summary>烟花起飞、到达与量化爆裂时刻单位为秒，位置以逻辑像素计。</summary>
    public readonly record struct Firework(double Launch, double FlightEnd, double Burst, double X, double Y, uint Seed)
    {
        /// <summary>爆裂点在场景中的纵坐标。</summary>
        public double BurstY
        {
            get
            {
                double p = Math.Clamp((Burst - Launch) / Math.Max(.001, FlightEnd - Launch), 0, 1);
                return 190 + (Y - 190) * p * (2 - p);
            }
        }
    }
    /// <summary>原版对象显式跳过的控制及条件。</summary>
    public readonly record struct Ignored(string Name, int Line, double Beat, string Reason);
    /// <summary>缓存通道在第一条片段开始前的值。面向读取方按升序索引。</summary>
    public sealed class Track : List<Segment>
    {
        public double InitialValue { get; }
        public Track(double initialValue) => InitialValue = initialValue;
    }

    public Dictionary<(string Name, int Proxy), Track> Tracks { get; } = [];
    public List<Callback> Callbacks { get; } = [];
    public List<SlashSpan> SlashSpans { get; } = [];
    public List<LoreleiSlash> Slashes { get; } = [];
    public List<Firework> Fireworks { get; } = [];
    public List<(double Time, int Scale)> Resolutions { get; } = [];
    public List<Ignored> NoOps { get; } = [];
    public IBeatClock Bpm { get; }
    public double End { get; private set; }
    public bool CustomSkinChangeEnabled { get; }
    readonly double scroll;

    /// <summary>编译自制协议事件。传入原始顺序的数据，诊断同步报告，MPF 执行由 MpfPlayback 驱动。</summary>
    public CustomTimeline(IEnumerable<ModEvent> mods, IBeatClock bpm, int proxies, double scroll, double duration,
        Func<string, bool, bool> config, Action<Diagnostic> diagnostic)
    {
        this.scroll = scroll;
        Bpm = bpm;
        End = duration;
        CustomSkinChangeEnabled = config("ENABLE_SKIN_CHANGE", false);
        double end = End;
        TimelineCompiler.Compile(mods, bpm, proxies, scroll, true, null, null, config, diagnostic,
            Tracks, Callbacks, SlashSpans, Slashes, Fireworks, Resolutions, NoOps, ref end);
        End = end;
    }

    public int CustomResolutionAt(double time,int normalWidth) => TimelineCompiler.ResolutionAt(Resolutions,time,End,normalWidth);
    public bool LegacyUiAt(double time) => Get("uimode", time) >= .5;
    public bool LegacyParticlesAt(double time) => Get("bgparticles200", time) >= .5;
    public int CustomSkinAt(double time) => CustomSkinChangeEnabled ? (int)Get("changeskin", time) : 0;

    /// <summary>交换输入 RGB 与 GameMaker BGR 的红蓝分量。</summary>
    public static uint SwapColor(double value)
    {
        uint color = unchecked((uint)(long)value) & 0xffffff;
        return (color & 0xff00) | (color >> 16) | ((color & 255) << 16);
    }

    double Raw(string name, double time, int proxy)
    {
        if (Tracks.TryGetValue((name, proxy), out var list))
        {
            int index = SortedSearch.UpperBound(list, time, static s => s.Time) - 1;
            return index >= 0 ? list[index].Data.At(time) : list.InitialValue;
        }
        return ModDefaults.Initial(name, proxy, scroll, true);
    }

    /// <summary>读取不含 MPF 写入的最终基础轨道，应用两个滤镜通道的有效下限。</summary>
    public double Get(string name, double time, int proxy = -1) => ModDefaults.VisibleValue(name, Raw(name, time, proxy));
}
