namespace KenomaGMK.Runtime.Mpf;

/// <summary>同一名称的区间共享脚本变量；开始和结束均为开区间边界，单位为拍。</summary>
public readonly record struct MpfRange(string Script, double StartBeat, double EndBeat);

/// <summary>函数调用所在的逻辑帧。宿主只在 AllowExternalEffects 时提交音频和判定累加等一次性副作用。</summary>
public readonly record struct MpfFrame(int Tick, double Beat, string Phase, bool AllowExternalEffects)
{
    /// <summary>从谱面起点算起的秒数。</summary>
    public double Seconds => Tick / 60d;
}

/// <summary>脚本与外部时钟、轨道及游戏状态之间的接口。所有方法由驱动线程同步调用。</summary>
public interface IMpfHost
{
    /// <summary>把谱面时间（秒）转换为拍数。</summary>
    double BeatAt(double seconds);
    /// <summary>清空脚本派生状态（如排队的 tween、临时判定窗口和随机种子），保留玩家已提交结果。</summary>
    void ResetSimulation();
    /// <summary>执行依赖宿主或时间轴的函数。重建期间使用模拟状态，禁止提交外部副作用。</summary>
    object? Invoke(string script, MpfFrame frame, MpfScriptLanguage.Context context, string function, object?[] arguments);
    /// <summary>全部区间执行完毕后处理本 tick 的延迟指令。</summary>
    void EndTick(MpfFrame frame);
    /// <summary>报告当前区间的执行错误。脚本下次进入区间时恢复。</summary>
    void ReportError(string script, MpfFrame frame, Exception error);
}

/// <summary>按注册顺序在 60 Hz 逻辑时钟上运行脚本。实例限单线程使用，宿主不得从回调中重入。</summary>
public sealed class MpfPlayback
{
    sealed class Script(string name, MpfScriptLanguage language)
    {
        internal readonly string Name = name;
        internal readonly MpfScriptLanguage Language = language;
        internal MpfScriptLanguage.Context Context = new();
        internal bool Initialized, Dead;
    }
    sealed class Range(MpfRange spec, Script script)
    {
        internal readonly MpfRange Spec = spec;
        internal readonly Script Script = script;
        internal bool Active;
    }

    readonly IMpfHost host;
    readonly Script[] scripts;
    readonly Range[] ranges;
    readonly bool realtime;
    readonly Action? randomUsed;
    MpfFrame frame;
    int tick = -1, consumedTick = -1;

    sealed class SessionHostBridge : IMpfHost
    {
        readonly IMpfSessionHost inner;
        readonly MpfModCommands commands;

        internal SessionHostBridge(IMpfSessionHost inner)
        {
            this.inner = inner;
            commands = new(inner.Clock, inner.ProxyCount, inner.Schedule,
                (name, proxy, value) => inner.WriteMod(name, proxy, value, null),
                (name, proxy, seconds) => inner.ReadMod(name, proxy, seconds, currentFrame),
                inner.QueueSetAtByBeat, inner.ExtendEnd);
        }

        MpfFrame currentFrame;

        public double BeatAt(double seconds) => inner.Clock.Beat(seconds);
        public void ResetSimulation() => inner.ResetSimulation();

        public object? Invoke(string script, MpfFrame frame, MpfScriptLanguage.Context context, string function, object?[] arguments)
        {
            currentFrame = frame;
            inner.BeginPhase(frame);
            return MpfCommonDispatch.Invoke(script, frame, context, inner.Session, commands,
                (name, proxy, seconds) => inner.ReadMod(name, proxy, seconds, currentFrame),
                function, arguments);
        }

        public void EndTick(MpfFrame frame)
        {
            currentFrame = frame;
            inner.BeginPhase(frame);
            inner.Schedule.Advance(frame.Seconds, frame.Beat);
            inner.AfterScheduleAdvance(frame);
        }

        public void ReportError(string script, MpfFrame frame, Exception error) => inner.ReportError(script, frame, error);
    }

    /// <summary>直接接入结构化宿主适配器与公共指令/变量分派，不再要求宿主自建解释器。</summary>
    public MpfPlayback(IReadOnlyDictionary<string, MpfScriptLanguage> programs, IEnumerable<MpfRange> ranges,
        IMpfSessionHost host, bool realtime, Action? randomUsed = null)
        : this(programs, ranges, new SessionHostBridge(host), realtime, randomUsed)
    {
    }

    /// <summary>绑定已解析的脚本和区间。realtime 为 false 时所有调用均使用模拟副作用策略。</summary>
    public MpfPlayback(IReadOnlyDictionary<string, MpfScriptLanguage> programs, IEnumerable<MpfRange> ranges,
        IMpfHost host, bool realtime, Action? randomUsed = null)
    {
        this.randomUsed = randomUsed;
        this.host = host;
        this.realtime = realtime;
        var byName = programs.ToDictionary(p => p.Key, p => new Script(p.Key, p.Value), StringComparer.Ordinal);
        scripts = byName.Values.ToArray();
        this.ranges = ranges.Select(r => new Range(r, byName[r.Script])).ToArray();
        Reset();
    }

    /// <summary>开始全新播放，释放旧变量并恢复预算。随后前进时可以再次提交实时事件。</summary>
    public void Reset()
    {
        consumedTick = -1;
        Rewind();
    }

    void Rewind()
    {
        host.ResetSimulation();
        tick = -1;
        var random = new MpfRandomStream(randomUsed);
        foreach (var range in ranges) range.Active = false;
        foreach (var script in scripts)
        {
            script.Dead = script.Initialized = false;
            var context = new MpfScriptLanguage.Context(random);
            context.Reset();
            context.Function = (name, args) => host.Invoke(script.Name, frame, context, name, args);
            script.Context = context;
        }
    }

    /// <summary>推进到指定秒，补齐跳过的 tick。重复时间不再执行。回退时静默重建。</summary>
    public void Update(double seconds) => Advance(seconds, realtime);

    /// <summary>在模拟模式下推进或回退至指定秒。随后恢复实时播放时跳过已处理时间段的外部事件。</summary>
    public void Seek(double seconds) => Advance(seconds, false);

    void Advance(double seconds, bool live)
    {
        if (!double.IsFinite(seconds) || seconds >= int.MaxValue / 60d)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        int target = seconds < 0 ? -1 : (int)Math.Floor(seconds * 60 + 1e-8);
        if (target < tick) Rewind();
        while (tick < target)
        {
            ++tick;
            double beat = host.BeatAt(tick / 60d);
            bool effects = live && tick > consumedTick;
            foreach (var range in ranges)
            {
                var script = range.Script;
                bool inside = beat > range.Spec.StartBeat && beat < range.Spec.EndBeat;
                if (!inside && !range.Active) continue;
                if (inside && !range.Active)
                {
                    script.Dead = false;
                    if (script.Language.RefreshOnEachRun)
                    {
                        script.Context.Reset();
                        script.Initialized = false;
                    }
                }
                var vars = script.Context.Variables;
                vars["beat"] = beat;
                vars["beatStart"] = range.Spec.StartBeat;
                vars["beatEnd"] = range.Spec.EndBeat;
                if (inside && !script.Initialized)
                {
                    script.Initialized = true;
                    Execute(script, new(tick, beat, "init", effects));
                }
                Execute(script, new(tick, beat, inside ? "main" : "finish", effects));
                range.Active = inside;
            }
            host.EndTick(new(tick, beat, "end", effects));
            consumedTick = Math.Max(tick, consumedTick);
        }
    }

    void Execute(Script script, MpfFrame current)
    {
        if (script.Dead) return;
        frame = current;
        try
        {
            script.Context.AdvanceTick(tick);
            script.Language.Run(script.Context, frame.Phase);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArithmeticException or NotSupportedException or ArgumentException)
        {
            script.Dead = true;
            host.ReportError(script.Name, frame, ex);
        }
    }
}
