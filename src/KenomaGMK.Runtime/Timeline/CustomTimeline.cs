using KenomaGMK.Core;
using KenomaGMK.Runtime.Particles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>obj_custom_gimmick 的 VSM/VSB 轨道编译结果。加载时解析端点和回调顺序，采样不改变时间轴。</summary>
/// <remarks>集合由时间轴持有；宿主可枚举它们，跨线程读取期间须保持集合及其内容不变。</remarks>
public sealed class CustomTimeline
{
    /// <summary>已解析的片段及其在输入事件序列中的原始位置，用于编辑器重算继承的流速。</summary>
    public sealed record Segment(ModSegment Data, int SourceIndex)
    {
        /// <summary>片段开始的歌曲秒数。</summary>
        public double Time => Data.Time;
        /// <summary>片段时长，单位秒。</summary>
        public double Duration => Data.Duration;
    }
    /// <summary>已触发的离散指令。Index 保留所有回调与斩击区间的全局顺序。</summary>
    public readonly record struct Callback(double Time, string Name, double Value, int Index, int SourceOrder);
    /// <summary>以 60 Hz 重复绘制的斩击区间。</summary>
    public readonly record struct SlashSpan(double Start, double End, int TickCount, int Index);
    /// <summary>Lorelei 批次在指定秒数采样调用时的颜色和次数。</summary>
    public readonly record struct LoreleiSlash(double Time, int Count, double Color, int Index);
    /// <summary>烟花起飞、到达与量化爆裂时刻单位为秒，位置以逻辑像素计。</summary>
    public readonly record struct Firework(double Launch, double FlightEnd, double Burst, double X, double Y, uint Seed);
    /// <summary>原版对象显式跳过的控制及条件。</summary>
    public readonly record struct Ignored(string Name, int Line, double Beat, string Reason);
    /// <summary>缓存通道在第一条片段开始前的值。面向读取方按升序索引。</summary>
    public sealed class Track : List<Segment>
    {
        /// <summary>该通道第一次写入前的值。</summary>
        public double InitialValue { get; }
        internal Track(double initialValue) => InitialValue = initialValue;
    }
    /// <summary>按名称、代理索引分组的片段，组内按开始秒与声明顺序排列。</summary>
    public Dictionary<(string Name, int Proxy), Track> Tracks { get; } = [];
    /// <summary>需由视觉或宿主事件层消费的回调。</summary>
    public List<Callback> Callbacks { get; } = [];
    /// <summary>有持续时间的 slash_anycol 事件。</summary>
    public List<SlashSpan> SlashSpans { get; } = [];
    /// <summary>Lorelei 斩击批次。</summary>
    public List<LoreleiSlash> Slashes { get; } = [];
    /// <summary>加载时用事件序号确定种子的烟花。</summary>
    public List<Firework> Fireworks { get; } = [];
    /// <summary>分辨率开关时间和 320×180 的倍率。</summary>
    public List<(double Time, int Scale)> Resolutions { get; } = [];
    /// <summary>兼容性跳过项，供宿主诊断。</summary>
    public List<Ignored> NoOps { get; } = [];
    /// <summary>输入谱面的拍秒映射。</summary>
    public IBeatClock Bpm { get; }
    /// <summary>含回调尾部的结束秒数。</summary>
    public double End { get; private set; }
    /// <summary>是否接受 changeskin。</summary>
    public bool CustomSkinChangeEnabled { get; }
    readonly double scroll;

    /// <summary>编译自制协议事件。传入原始顺序的数据，诊断同步报告，MPF 执行由 MpfPlayback 驱动。</summary>
    public CustomTimeline(IEnumerable<ModEvent> mods, IBeatClock bpm, int proxies, double scroll, double duration,
        Func<string, bool, bool> config, Action<Diagnostic> diagnostic)
    {
        this.scroll = scroll;
        Bpm = bpm;
        End = duration;
        // SongResources 可从磁盘读取配置。每次编译内，每项只读取一次以保持快照一致。
        var switches = new Dictionary<(string,bool),bool>();
        bool ReadSwitch(string name, bool fallback)
        {
            if (!switches.TryGetValue((name,fallback),out bool value))
                switches[(name,fallback)] = value = config(name,fallback);
            return value;
        }
        Func<string,bool,bool> readSwitch = ReadSwitch;
        CustomSkinChangeEnabled = readSwitch("ENABLE_SKIN_CHANGE", false);
        int sequence = 0;
        double slashColor = 16777215;
        List<Segment> freezes = [];
        foreach (var (e, i) in mods.Select((e, i) => (e, i)).OrderBy(item => item.e.Beat).ThenBy(item => item.e.Order))
        {
            if (e.Name.StartsWith('!')) continue;
            if (CustomScope.NoOpReason(e.Name, readSwitch) is { } reason)
            {
                NoOps.Add(new(e.Name, e.SourceLine, e.Beat, reason));
                continue;
            }
            double start = bpm.Time(e.Beat), span = e.Duration * 60 / bpm.BpmAtBeat(e.Beat);
            void Constant(string name, double value) => Add(name, -1, new(start, 0, value, value, "linear"), i);
            void Emit(double life, int order = -1)
            {
                Callbacks.Add(new(start, e.Name, e.To, sequence++, order));
                End = Math.Max(End, start + life);
            }
            switch (e.Name)
            {
                case "set_resolution":
                    Resolutions.Add((start, e.To == 573613 ? 1 : (int)Math.Clamp(Math.Round(e.To, MidpointRounding.ToEven), 1, 8)));
                    End = Math.Max(End, start);
                    continue;
                case "sc_firework_color":
                    if (e.From != 573613) Constant("scfw_star_col", SwapColor(e.From));
                    if (e.To != 573613) Constant("scfw_burst_col", SwapColor(e.To));
                    End = Math.Max(End, start);
                    continue;
                case "sc_firework":
                    uint seed = unchecked((uint)e.Order * 65537 + 1141);
                    double x = 10 + Math.Min(94, Math.Floor(ParticleMotion.Hash(seed) * 95)) + 206 * Math.Min(1, Math.Floor(ParticleMotion.Hash(seed + 1) * 2));
                    double y = e.To == 573613 ? 20 + Math.Min(70, Math.Floor(ParticleMotion.Hash(seed + 2) * 71)) : e.To;
                    double climb = e.From == 573613 ? 1 : Math.Max(0, e.From);
                    double finish = Math.Max(start, bpm.Time(e.Beat + climb)), burst = Math.Ceiling(finish * 60 - 1e-8) / 60;
                    Fireworks.Add(new(start, finish, burst, x, y, seed + 3));
                    End = Math.Max(End, burst + 2);
                    continue;
                case "sg_endblip":
                case "sg_endblip_destroy":
                    Emit(1); continue;
                case "df_sideline2":
                    Emit(.75, e.Order); continue;
                case "lr_sides_blue":
                case "lr_sides_red":
                case "lr_sides_rev_blue":
                case "lr_sides_rev_red":
                    Emit(1d / 3); continue;
                case "lr_slash_color":
                    if (e.To != 573613) Constant(e.Name, slashColor = e.To);
                    End = Math.Max(End, start);
                    continue;
                case "lr_slash":
                    int count = e.From == 573613 ? 1 : (int)Math.Clamp(Math.Floor(e.From), 1, 64);
                    Slashes.Add(new(start, count, e.To == 573613 ? slashColor : e.To, e.Order));
                    End = Math.Max(End, start + 1);
                    continue;
            }
            if (CustomScope.IsSideCallback(e.Name)) { Emit(1); continue; }
            if (e.Name is "fx_underwater" or "fx_chroma_distort" && (e.From != 573613 && e.From < .01 || e.To != 573613 && e.To < .01))
                diagnostic(new("fx", e.SourceLine, $"{e.Name}: values below 0.01 black out the original game; preview and saved/exported VSM clamp them to 0.01."));
            End = Math.Max(End, start + span);
            if (e.Name == "fx_colorise")
            {
                NoOps.Add(new(e.Name, e.SourceLine, e.Beat, "Custom Gimmicks v1.12.7: unregistered ID is skipped by updateMods; the three suffixed colorise controls remain active."));
                continue;
            }
            if (e.Name is "pburstleft" or "pburstright") End = Math.Max(End, start + 4);
            if (e.Name == "plaudite_pburst") End = Math.Max(End, start + 2 + (e.From > 0 ? Math.Max(0, e.To) / 1000 : 0));
            if (e.Name == "freeze")
            {
                double first = ModSegment.FreezeValue(start * 1000, e.From), last = ModSegment.FreezeValue(start * 1000, e.To);
                freezes.Add(new(new(start, 0, first, first, "linear"), i));
                freezes.Add(new(new(start + span, 0, last, last, "linear"), i));
                continue;
            }
            if (!Easings.IsKnown(e.Ease)) { diagnostic(new("timeline", e.Order + 1, $"Unsupported easing {e.Ease}; event not rendered.", true)); continue; }
            if (e.Proxy >= proxies) { diagnostic(new("timeline", e.Order + 1, $"Proxy {e.Proxy} is outside !proxies:{proxies}.", true)); continue; }
            if (e.Name == "slash_anycol" && e.To > 0)
            {
                if (span <= 0) Emit(1);
                else
                {
                    double ticks = Math.Ceiling(span * 60);
                    SlashSpans.Add(new(start, start + span, ticks >= int.MaxValue ? int.MaxValue : Math.Max(1, (int)ticks), sequence++));
                    End = Math.Max(End, start + span + 1);
                }
                continue;
            }
            if (e.Name == "recolor") { Constant("curcolor", Math.Floor(ParticleMotion.Hash(unchecked((uint)e.Order * 17 + 9127)) * 256)); continue; }
            double current = e.Name == "angelstar_checker_set" ? 0 : Raw(e.Name, start, e.Proxy);
            Add(e.Name, e.Proxy, ModSegment.Resolve(e.Name, start, span, e.From, e.To, e.Ease, current), i);
        }
        if (freezes.Count != 0)
        {
            var freezeTrack = new Track(0);
            freezeTrack.AddRange(freezes.OrderBy(s => s.Time));
            Tracks[("freeze", -1)] = freezeTrack;
        }
    }

    /// <summary>交换输入 RGB 与 GameMaker BGR 的红蓝分量。</summary>
    public static uint SwapColor(double value)
    {
        uint color = unchecked((uint)(long)value) & 0xffffff;
        return (color & 0xff00) | (color >> 16) | ((color & 255) << 16);
    }
    void Add(string name, int proxy, ModSegment segment, int index)
    {
        if (!Tracks.TryGetValue((name, proxy), out var list)) Tracks[(name, proxy)] = list = new Track(ModDefaults.Initial(name, proxy, scroll, true));
        list.Add(new(segment, index));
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
