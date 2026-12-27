using KenomaGMK.Core;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>CustomTimeline 与 GimmickTimeline 共用的唯一 VSM/VSB 谱面事件编译器。</summary>
internal static class TimelineCompiler
{
    internal static (double Time, double Bpm) ModTimingAtBeat(IBeatClock clock, GimmickDefinition? data, double beat) =>
        data?.UsesNativeModTiming == true && clock is BpmMap map
            ? map.NativeGimmickAtBeat(beat)
            : (clock.Time(beat), clock.BpmAtBeat(beat));

    internal static int ResolutionAt(IReadOnlyList<(double Time,int Scale)> resolutions,double time,double end,int normalWidth)
    {
        int i=SortedSearch.UpperBound(resolutions,time,static item=>item.Time)-1;
        return i<0 || resolutions[i].Scale<=1 || time>=end ? normalWidth : 320*resolutions[i].Scale;
    }

    internal static void Compile(
        IEnumerable<ModEvent> mods,
        IBeatClock bpm,
        int proxies,
        double scroll,
        bool customObject,
        NativeGimmickProfile? nativeProfile,
        GimmickDefinition? nativeData,
        Func<string, bool, bool> config,
        Action<Diagnostic> diagnostic,
        Dictionary<(string Name, int Proxy), CustomTimeline.Track> tracks,
        List<CustomTimeline.Callback> callbacks,
        List<CustomTimeline.SlashSpan> slashSpans,
        List<CustomTimeline.LoreleiSlash> slashes,
        List<CustomTimeline.Firework> fireworks,
        List<(double Time, int Scale)> resolutions,
        List<CustomTimeline.Ignored> noOps,
        ref double end)
    {
        var switches = new Dictionary<(string, bool), bool>();
        bool ReadSwitch(string name, bool fallback)
        {
            if (!switches.TryGetValue((name, fallback), out bool value))
                switches[(name, fallback)] = value = config(name, fallback);
            return value;
        }
        Func<string, bool, bool> readSwitch = ReadSwitch;

        int sequence = 0;
        double currentEnd = end;
        double slashColor = 16777215;
        double loreleiColor = nativeData?.HasBehavior("palette-slash") == true ? NativeLorelei.Palette[0] : 16777215;
        var freezes = new List<CustomTimeline.Segment>();

        double Initial(string name, int proxy) =>
            ModDefaults.Initial(name, proxy, scroll, customObject, nativeData?.Defaults);

        void AddSegment(string name, int proxy, ModSegment segment, int sourceIndex, ModEvent? sourceEvent)
        {
            if (!tracks.TryGetValue((name, proxy), out var list))
                tracks[(name, proxy)] = list = new CustomTimeline.Track(Initial(name, proxy));
            list.Add(new(segment, sourceIndex, sourceEvent));
        }

        void Constant(string name, double value, int sourceIndex, ModEvent? sourceEvent, double at) =>
            AddSegment(name, -1, new(at, 0, value, value, "linear"), sourceIndex, sourceEvent);

        double Raw(string name, double time, int proxy)
        {
            if (tracks.TryGetValue((name, proxy), out var list))
            {
                int index = SortedSearch.UpperBound(list, time, static s => s.Time) - 1;
                return index >= 0 ? list[index].Data.At(time) : list.InitialValue;
            }
            return Initial(name, proxy);
        }

        foreach (var (e, i) in mods.Select((e, i) => (e, i)).OrderBy(item => item.e.Beat)
            .ThenBy(item => item.e.Name == ChartModNames.ResetScrollSpeed ? 0 : 1).ThenBy(item => item.e.Order))
        {
            if (e.Name.StartsWith('!')) continue;
            if (nativeData?.SourceNoOps.TryGetValue(e.Name, out string? sourceReason) == true)
            {
                noOps.Add(new(e.Name, e.SourceLine, e.Beat, sourceReason));
                continue;
            }
            if (nativeData?.UnavailableCallbacks.TryGetValue(e.Name, out string? unavailable) == true)
            {
                nativeProfile?.Fail("callback/" + e.Name, unavailable);
                continue;
            }
            if (customObject && CustomScope.NoOpReason(e.Name, readSwitch) is { } reason)
            {
                noOps.Add(new(e.Name, e.SourceLine, e.Beat, reason));
                continue;
            }

            var (start, startBpm) = ModTimingAtBeat(bpm, nativeData, e.Beat);
            double span = e.Duration * 60 / startBpm;
            void Emit(double life, int order = -1)
            {
                callbacks.Add(new(start, e.Name, e.To, sequence++, order));
                currentEnd = Math.Max(currentEnd, start + life);
            }

            if (e.Name == ChartModNames.ResetScrollSpeed)
            {
                // CGMK start callback writes cc.mod_scrollspeed once, before this tick's
                // chart tweens. It neither cancels an active scroll tween nor uses v1/v2.
                var last = tracks.GetValueOrDefault(("scrollspeed", -1))?.LastOrDefault();
                if (last == null || last.Duration <= 0 || start > last.Time + last.Duration)
                    Constant("scrollspeed", scroll, i, e, start);
                currentEnd = Math.Max(currentEnd, start);
                continue;
            }

            if (customObject && CustomScope.IsPresentationCallback(e.Name))
            {
                // Like the source callbacks, write the global controller once at start.
                if (CustomScope.PresentationValue(e.Name, e.From, e.To) is { } value)
                    Constant(e.Name, value, i, e, start);
                currentEnd = Math.Max(currentEnd, start);
                continue;
            }

            if (customObject && e.Name is "set_resolution" or "sc_firework_color" or "sc_firework")
            {
                switch (e.Name)
                {
                    case "set_resolution":
                        resolutions.Add((start, e.To == 573613 ? 1 : (int)Math.Clamp(Math.Round(e.To, MidpointRounding.ToEven), 1, 8)));
                        currentEnd = Math.Max(currentEnd, start);
                        break;
                    case "sc_firework_color":
                        if (e.From != 573613) Constant("scfw_star_col", CustomTimeline.SwapColor(e.From), i, e, start);
                        if (e.To != 573613) Constant("scfw_burst_col", CustomTimeline.SwapColor(e.To), i, e, start);
                        currentEnd = Math.Max(currentEnd, start);
                        break;
                    case "sc_firework":
                        uint seed = unchecked((uint)e.Order * 65537 + 1141);
                        double x = 10 + Math.Min(94, Math.Floor(ParticleMotion.Hash(seed) * 95)) + 206 * Math.Min(1, Math.Floor(ParticleMotion.Hash(seed + 1) * 2));
                        double y = e.To == 573613 ? 20 + Math.Min(70, Math.Floor(ParticleMotion.Hash(seed + 2) * 71)) : e.To;
                        double climb = e.From == 573613 ? 1 : Math.Max(0, e.From);
                        double finish = Math.Max(start, bpm.Time(e.Beat + climb)), burst = Math.Ceiling(finish * 60 - 1e-8) / 60;
                        fireworks.Add(new(start, finish, burst, x, y, seed + 3));
                        currentEnd = Math.Max(currentEnd, burst + 2);
                        break;
                }
                continue;
            }

            if (nativeData?.Signals.TryGetValue(e.Name, out var route) == true)
            {
                if (route.MinimumExclusive is { } minimum && e.To <= minimum) continue;
                if (route.Operation == "random-write")
                {
                    double value = Math.Floor(ParticleMotion.Hash(unchecked((uint)e.Order * route.SeedMultiplier + route.SeedOffset)) * route.RandomScale);
                    Constant(route.Target!, value, i, e, start);
                }
                else callbacks.Add(new(start, route.Signal, e.To, sequence++, e.Order));
                currentEnd = Math.Max(currentEnd, route.AbsoluteEnd ?? start + route.Lifetime);
                continue;
            }

            if (customObject && e.Name is "sg_endblip" or "sg_endblip_destroy") { Emit(1); continue; }

            bool storyCallback = nativeData?.Sequence is { } sourceSequence &&
                (sourceSequence.Story.Any(cue => cue.Trigger == e.Name) || sourceSequence.AudioCues.Any(cue => cue.Trigger == e.Name)
                    || sourceSequence.MusicFades.Any(fade => fade.Trigger == e.Name) || sourceSequence.SongSeeks.Any(seek => seek.Trigger == e.Name)
                    || sourceSequence.SceneActions.Any(action => action.Trigger == e.Name));
            if (nativeData?.Interludes.Any(interlude => interlude.Trigger == e.Name) == true || storyCallback)
            {
                callbacks.Add(new(start, e.Name, e.To, sequence++));
                currentEnd = Math.Max(currentEnd, start + (e.Name == "self_gravefg" ? 8 : 0));
                if (storyCallback)
                {
                    var story = nativeData!.Sequence!;
                    currentEnd = Math.Max(currentEnd, story.StoryWindows.Where(w => w.Trigger == e.Name)
                        .Select(w => w.Destroy ?? (w.Clear is { } clear ? clear + w.ExitSeconds :
                            story.Story.Where(cue => cue.Trigger == e.Name).Select(cue => cue.Time + cue.Text.Length / (100 * cue.Speed)).DefaultIfEmpty(start).Max()))
                        .DefaultIfEmpty(start).Max());
                }
                continue;
            }

            if (nativeData?.CallbackCancels.ContainsKey(e.Name) == true)
            {
                callbacks.Add(new(start, e.Name, e.To, sequence++));
                currentEnd = Math.Max(currentEnd, start);
                continue;
            }

            if (nativeData?.Callbacks.TryGetValue(e.Name, out var nativeDrawings) == true)
            {
                if (nativeData.CallbackConstraints.TryGetValue(e.Name, out var constraint) && !constraint.Accepts(e.To))
                {
                    diagnostic(new("native-gimmick/" + e.Name, e.SourceLine,
                        $"Callback value must be {(constraint.Integer ? "an integer " : "")}{constraint.Minimum}..{constraint.Maximum}; event skipped.", true));
                    continue;
                }
                double lifetime = nativeData.CallbackLifetimes.GetValueOrDefault(e.Name, nativeDrawings.Max(d => d.Lifetime));
                currentEnd = Math.Max(currentEnd, start + lifetime);
                callbacks.Add(new(start, e.Name, e.To, sequence++));
                continue;
            }

            if (customObject && e.Name == "df_sideline2") { Emit(.75, e.Order); continue; }
            if (customObject && e.Name == "df_grid_col")
            {
                Constant(e.Name, e.To, i, e, start);
                currentEnd = Math.Max(currentEnd, start);
                continue;
            }
            if (customObject && e.Name == "slash_anycol_new")
            {
                int count = e.From == 573613 ? 1 : (int)Math.Clamp(Math.Round(e.From), 0, 4096);
                callbacks.Add(new(start, e.Name, e.To, sequence++, e.Order) { Repeat = count });
                currentEnd = Math.Max(currentEnd, start + Math.Max(0, Raw("slash_anycol_close_time", start, -1)));
                continue;
            }

            if (nativeData?.SideCallbacks.ContainsKey(e.Name) == true)
            {
                if (nativeData.PositiveSideCallbacks.Contains(e.Name) && e.To <= 0) continue;
                Emit(1,e.Order);
                continue;
            }

            if (LoreleiSides.IsCallback(e.Name) && nativeData?.Callbacks.ContainsKey(e.Name) != true)
            {
                if (!customObject && nativeData?.HasBehavior("grid-sides") != true)
                    noOps.Add(new(e.Name, e.SourceLine, e.Beat, "Lorelei sides require a Custom, Distorted Fate or First Breath gimmick object."));
                else Emit(LoreleiSides.Lifetime);
                continue;
            }

            if (e.Name is "fx_underwater" or "fx_chroma_distort" && (e.From != 573613 && e.From < .01 || e.To != 573613 && e.To < .01))
                diagnostic(new("fx", e.SourceLine, $"{e.Name}: values below 0.01 black out the original game; preview and saved/exported VSM clamp them to 0.01."));

            if (e.Name is "lr_slash" or "lr_slash_color" or "lr_slash_col")
            {
                if (NativeLorelei.TryAdd(nativeData, e, start, span, ref loreleiColor, slashes, ref currentEnd)) continue;
                if (!customObject)
                {
                    noOps.Add(new(e.Name, e.SourceLine, e.Beat, "LR Extra Gimmicks requires obj_custom_gimmick."));
                    continue;
                }
                if (e.Name == "lr_slash_col")
                {
                    // 1.15 supplies RGB; keep the pre-1.15 BGR alias for older charts.
                    if (e.To != 573613) Constant(e.Name, slashColor = CustomTimeline.SwapColor(e.To), i, e, start);
                    currentEnd = Math.Max(currentEnd, start);
                }
                else if (e.Name == "lr_slash_color")
                {
                    if (e.To != 573613) Constant(e.Name, slashColor = e.To, i, e, start);
                    currentEnd = Math.Max(currentEnd, start);
                }
                else
                {
                    int count = e.From == 573613 ? 1 : (int)Math.Clamp(Math.Round(e.From), 0, 4096);
                    slashes.Add(new(start, count, e.To == 573613 ? slashColor : CustomTimeline.SwapColor(e.To), e.Order));
                    currentEnd = Math.Max(currentEnd, start + Math.Max(0, Raw("lr_slash_close_time", start, -1)));
                }
                continue;
            }

            if (KenomaGMK.Runtime.Sequence.NativeSequenceEmitter.SlashCount(nativeData?.Sequence,e.Name,span*1000) is { } slashCount)
            {
                if (slashCount > 4096) diagnostic(new("native-sequence", e.SourceLine, "Slash callback exceeds 4096 instances; skipped.", true));
                else
                {
                    callbacks.Add(new(start, e.Name, slashCount, sequence++));
                    currentEnd = Math.Max(currentEnd, start + 1);
                }
                continue;
            }

            if (customObject && CustomScope.SideKind(e.Name) != null) { Emit(1,e.Order); continue; }

            currentEnd = Math.Max(currentEnd, start + span);
            if (customObject && e.Name == "fx_colorise")
            {
                noOps.Add(new(e.Name, e.SourceLine, e.Beat, "Custom Gimmicks v1.12.7: unregistered ID is skipped by updateMods; the three suffixed colorise controls remain active."));
                continue;
            }
            if (e.Name is "pburstleft" or "pburstright") currentEnd = Math.Max(currentEnd, start + 4);
            else if (e.Name == "plaudite_pburst") currentEnd = Math.Max(currentEnd, start + 2 + (e.From > 0 ? Math.Max(0, e.To) / 1000 : 0));
            if (e.Name == "freeze")
            {
                double first = ModSegment.FreezeValue(start * 1000, e.From), last = ModSegment.FreezeValue(start * 1000, e.To);
                freezes.Add(new(new(start, 0, first, first, "linear"), i, e));
                freezes.Add(new(new(start + span, 0, last, last, "linear"), i, e));
                continue;
            }
            if (!Easings.IsKnown(e.Ease)) { diagnostic(new("timeline", e.Order + 1, $"Unsupported easing {e.Ease}; event not rendered.", true)); continue; }
            if (e.Proxy >= proxies) { diagnostic(new("timeline", e.Order + 1, $"Proxy {e.Proxy} is outside !proxies:{proxies}.", true)); continue; }
            if (e.Name == "slash_anycol" && e.To > 0)
            {
                if (span <= 0) Emit(Math.Max(0, Raw("slash_anycol_close_time", start, -1)));
                else
                {
                    double ticks = Math.Ceiling(span * 60);
                    slashSpans.Add(new(start, start + span, ticks >= int.MaxValue ? int.MaxValue : Math.Max(1, (int)ticks), sequence++));
                    currentEnd = Math.Max(currentEnd, start + span + Math.Max(0, Raw("slash_anycol_close_time", start + span, -1)));
                }
                continue;
            }
            if (e.Name == "recolor") { Constant("curcolor", Math.Floor(ParticleMotion.Hash(unchecked((uint)e.Order * 17 + 9127)) * 256), i, e, start); continue; }
            double current = e.Name == "angelstar_checker_set" || nativeData?.HasBehavior("instruction-panel") == true &&
                e.Name is "sg_endblip" or "sg_endblip_destroy" ? 0 : Raw(e.Name, start, e.Proxy);
            AddSegment(e.Name, e.Proxy, ModSegment.Resolve(e.Name, start, span, e.From, e.To, e.Ease, current), i, e);
        }
        if (freezes.Count != 0)
        {
            var freezeTrack = new CustomTimeline.Track(0);
            freezeTrack.AddRange(freezes.OrderBy(s => s.Time));
            tracks[("freeze", -1)] = freezeTrack;
        }
        end = currentEnd;
    }
}
