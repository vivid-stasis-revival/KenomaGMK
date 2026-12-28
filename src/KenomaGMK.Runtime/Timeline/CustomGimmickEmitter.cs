using System.Numerics;
using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>
/// 统一生成 obj_custom_gimmick 的公共绘制命令与烟花批次，
/// 消除 K/G CustomGimmickRenderer/SceneRenderer 与 NVS CustomGimmickPlayback 的平行实现。
/// </summary>
public static class CustomGimmickEmitter
{
    public readonly record struct FireworkFragmentPose(double X, double Y, int Frame);
    public readonly record struct FireworkRocketPose(double X, double Size, double Y, double Angle);
    public readonly record struct FireworkGroup(double Rgb, IReadOnlyList<FireworkRocketPose> Rockets, IReadOnlyList<FireworkFragmentPose> Fragments);

    public static void AppendDecorations(
        double time,
        double beat,
        bool dfEnabled,
        Func<string, double> readMod,
        IReadOnlyList<NativeEffectEvent> events,
        CustomStarTimeline? stars,
        IReadOnlyList<CustomTimeline.Callback> callbacks,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects)
    {
        AppendWorld(time,beat,dfEnabled,readMod,events,stars,sprites,rects,inlineFlashes:true);
        int blipOrder = 20000;
        NativeBehaviorEmitter.EmitEndBlip(EndBlipBirth(callbacks, time), time, sprites, rects, ref blipOrder);
    }

    public static void AppendWorld(double time,double beat,bool dfEnabled,Func<string,double> readMod,
        IReadOnlyList<NativeEffectEvent> events,CustomStarTimeline? stars,List<NativeSpriteCommand> sprites,List<NativeRectCommand> rects,
        bool inlineFlashes = false)
    {
        int order = 0;
        AppendGridBase(null, dfEnabled, readMod, sprites, rects, ref order);
        foreach (var ev in events)
        {
            double age = time - ev.TimeMs / 1000.0;
            if (inlineFlashes && dfEnabled && ev.Name == "df_sideline2") NativeBehaviorEmitter.EmitGridFlash(null, age, sprites, ref order);
            NativeBehaviorEmitter.EmitLoreleiSide("sp_lorelei_sidething", ev.Name, age, sprites, ref order);
        }
        if (stars != null)
        {
            int dummyOrder = 10000;
            foreach (bool mask in new[] { false, true })
                NativeBehaviorEmitter.EmitCustomStars(stars.At(time, mask), sprites, ref dummyOrder);
        }

        AppendCovers(beat, readMod, sprites, rects, ref order);
    }

    static void AppendGridBase(GimmickDefinition? definition, bool enabled, Func<string,double> mod,
        List<NativeSpriteCommand> sprites, List<NativeRectCommand> rects, ref int order)
    {
        var behavior = definition?.Behavior("grid-sides");
        if (behavior == null && !enabled) return;
        NativeBehaviorEmitter.EmitGridBase(behavior == null ? null : definition, behavior, mod,
            behavior == null, sprites, rects, ref order);
    }

    /// <summary>Native grids flash immediately after the grid. Custom flashes are
    /// emitted later in the before-hold pass, never twice in the same frame.</summary>
    public static void AppendGrid(GimmickTimeline timeline, double time, bool enabled,
        List<NativeSpriteCommand> sprites, List<NativeRectCommand> rects)
    {
        int order = 0;
        var definition = timeline.Native?.Data;
        AppendGridBase(definition, enabled, name => timeline.Get(name, time), sprites, rects, ref order);
        if (definition?.HasBehavior("grid-sides") == true)
            AppendGridFlashes(timeline, time, enabled, sprites, ref order);
    }

    public static void AppendSides(GimmickTimeline timeline, double time, List<NativeSpriteCommand> sprites) =>
        GimmickStageEmitter.AppendSideCallbacks(timeline.Native?.Data, timeline.IsCustomGimmick,
            timeline.Callbacks, time, sprites);

    public static void AppendLoreleiSides(GimmickTimeline timeline, double time, List<NativeSpriteCommand> sprites)
    {
        if (!LoreleiSides.Supports(timeline, timeline.IsCustomGimmick)) return;
        var definition = timeline.Native?.Data;
        string sprite = definition?.Behavior("grid-sides")?.Text("sides", "sp_lorelei_sidething") ?? "sp_lorelei_sidething";
        int order = 0;
        var callbacks = timeline.Callbacks;
        for (int i = SortedSearch.LowerBound(callbacks, time - LoreleiSides.Lifetime, static e => e.Time);
            i < callbacks.Count && callbacks[i].Time <= time; i++)
        {
            var cb = callbacks[i];
            if (definition?.Callbacks.ContainsKey(cb.Name) != true)
                NativeBehaviorEmitter.EmitLoreleiSide(sprite, cb.Name, time - cb.Time, sprites, ref order);
        }
    }

    public static void AppendSlashes(GimmickTimeline timeline, double time, List<NativeLineCommand> lines,
        List<(double Time, uint Seed, int Index)>? scratch = null) =>
        AppendSlashes(time, timeline.Callbacks, timeline.SlashSpans,
            birth => timeline.Get("set_slash_col", birth), lines, scratch,
            birth => timeline.Get("slash_anycol_close_time", birth), timeline.SlashLookback);

    public static void AppendLoreleiSlashes(GimmickTimeline timeline, double time, List<NativeLineCommand> lines)
    {
        var slashes = timeline.LoreleiSlashes;
        int first = SortedSearch.LowerBound(slashes, time - timeline.SideSlashLookback, static e => e.Time);
        if (first >= slashes.Count || slashes[first].Time > time) return;
        int end = SortedSearch.UpperBound(slashes, time, static e => e.Time);
        int order = 0;
        NativeLorelei.AppendLines(slashes, first, end, time, lines, ref order,
            timeline.IsCustomGimmick ? birth => timeline.Get("lr_slash_close_time", birth) : null);
    }

    public static void AppendGridFlashes(GimmickTimeline timeline, double time, bool enabled,
        List<NativeSpriteCommand> sprites)
    {
        int order = 0;
        AppendGridFlashes(timeline, time, enabled, sprites, ref order);
    }

    static void AppendGridFlashes(GimmickTimeline timeline, double time, bool enabled,
        List<NativeSpriteCommand> sprites, ref int order)
    {
        if (timeline.IsCustomGimmick && !enabled) return;
        var callbacks=timeline.Callbacks;
        for (int i=SortedSearch.LowerBound(callbacks,time-.75,static e=>e.Time);
            i<callbacks.Count && callbacks[i].Time<=time; i++)
            if (callbacks[i].Name=="df_sideline2")
                NativeBehaviorEmitter.EmitGridFlash(timeline.Native?.Data?.Sprites,time-callbacks[i].Time,sprites,ref order);
    }

    public static double? EndBlipBirth(IReadOnlyList<CustomTimeline.Callback> callbacks, double time)
    {
        double? birth = null;
        foreach (var cb in callbacks)
        {
            if (cb.Time > time) break;
            if (cb.Name == "sg_endblip") birth = cb.Time;
            else if (cb.Name == "sg_endblip_destroy") birth = null;
        }
        return birth;
    }

    public static void AppendCovers(double beat, Func<string,double> mod,
        List<NativeSpriteCommand> sprites, List<NativeRectCommand> rects, ref int order)
    {
        // draw_sprite_ext truncates its alpha to an 8-bit vertex channel.
        double Opacity(string name) => Math.Floor(Math.Clamp(mod(name), 0, 1) * 255) / 255;
        NativeBehaviorEmitter.AddRect(rects, ref order, 0, 0, 320, 180, 0xFFFFFF, Opacity("wflash"), GimmickStages.Cover);
        int phase = (int)((Math.Floor(beat * 16) % 4 + 4) % 4);
        for (int i = 0; i < 4; i++)
            NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_static", i is 1 or 2 ? 160 : 0, i >= 2 ? 90 : 0,
                2.5, 1.40625, Opacity("static"), (phase + i) % 4, stage: GimmickStages.Cover);
        foreach (var (name, sprite) in new[] { ("cover2", "sp_cover2"), ("cover3", "sp_cover3"), ("cover1", "sp_cover4") })
            NativeBehaviorEmitter.AddSprite(sprites, ref order, sprite, 0, 0, alpha: Opacity(name), colorBgr: 0,
                stage: GimmickStages.Cover, stretchToScreen: true);
    }

    public readonly record struct TextBlock(IReadOnlyList<string> Rows,CustomTextLayout Layout,int Alignment,uint Rgb,float Alpha);

    /// <summary>Resolve authored text once. A measuring editor may request an invisible block;
    /// the host still owns its font, glyph advances, optional trailing-space policy and selection bounds.</summary>
    public static TextBlock? EvaluateText(string id,string cue,Func<string,double> readMod,float lineHeight,
        Func<string,float>? measure,bool includeInvisible=false,bool trimUnwrapped=false)
    {
        if (string.IsNullOrWhiteSpace(cue)) return null;
        bool legacy = id.Length == 0;
        string suffix = legacy ? "" : "_" + id;
        double M(string key) => readMod(key + suffix);
        double alpha = M("textalp"), scale = M("textscale");
        if ((!includeInvisible && alpha <= 0) || Math.Abs(scale) < .001 || Math.Abs(scale) > 1000) return null;
        float x = (float)(M("textX") + (legacy ? 0 : readMod("textX" + suffix + "b")));
        float y = (float)(M("textY") + (legacy ? 0 : readMod("textY" + suffix + "b")));
        int alignH = legacy ? 1 : CustomTextLayout.Mod3(M("textalignh"));
        int alignV = legacy ? 0 : CustomTextLayout.Mod3(M("textalignv"));
        double width = legacy ? -1 : M("textmaxwidth") * 10;
        var rows = CustomTextLayout.WrapLines(cue,width,measure);
        if(trimUnwrapped && width<=0) for(int i=0;i<rows.Count;i++) rows[i]=rows[i].TrimEnd();
        var layout = CustomTextLayout.Create(x, y, (float)scale, (float)M("textrot"), lineHeight,
            legacy ? -1 : M("textsep"), rows.Count, alignV);
        uint rgb=(uint)Math.Clamp(M(legacy ? "textcolhex" : "textcolrgb"),0,16777215);
        return new(rows,layout,alignH,rgb,(float)alpha);
    }

    public static void AppendText(
        IReadOnlyList<SongTextTrack<SongCue>> tracks,
        double beat,
        Func<string, double> readMod,
        float lineHeight,
        Func<string, float>? measure,
        List<NativeTextCommand> output,
        string font = "default")
    {
        foreach (var track in tracks)
        {
            if(EvaluateText(track.Id,track.At(beat),readMod,lineHeight,measure) is not {} block) continue;
            var rows=block.Rows;
            var layout=block.Layout;
            float top=layout.Top,step=layout.Step;
            var matrix=layout.Matrix;
            uint bgr=Color.RgbToBgr(block.Rgb);
            int alignH=block.Alignment;
            float alpha=block.Alpha;
            foreach (string row in rows)
            {
                output.Add(new(row, 0, top, font, 1, bgr, (float)alpha, alignH, GimmickStages.Subtitles) { Transform = matrix });
                top += step;
            }
        }
    }

    public static IEnumerable<NativeCustomImage> EvaluateImages<TTracks>(VspImages images, TTracks tracks)
        where TTracks : struct, ICustomImageTracks
    {
        foreach (var item in images.Items)
            if (CustomImagePose.TryEvaluate(item.Id, item.Width, item.Height, item.Frames, item.Lane, tracks, out var pose))
                yield return new(item.Asset.Path, item.Asset.Width, item.Asset.Height, item.Frames, pose.Frame,
                    pose.Matrix, pose.Rgb, (float)pose.Alpha, item.DrawPriority)
                {
                    MaskStage = item.Options.Mask,
                    Blend = KenomaGMK.Graphics.SurfaceBlend.FromVsp(item.Options.Blend, item.Options.Source, item.Options.Destination)
                };
    }

    public static void AppendSlashes(
        double time,
        IReadOnlyList<CustomTimeline.Callback> callbacks,
        IReadOnlyList<CustomTimeline.SlashSpan> slashSpans,
        Func<double, double> sampleSlashColorRgbAtTime,
        List<NativeLineCommand> lines,
        List<(double Time, uint Seed, int Index)>? scratch = null,
        Func<double,double>? closeTime = null, double lookback = 1)
    {
        Dictionary<int, CustomTimeline.Callback>? bursts = null;
        var instances = scratch ?? [];
        instances.Clear();
        for (int i = SortedSearch.LowerBound(callbacks, time - lookback, static e => e.Time); i < callbacks.Count && callbacks[i].Time <= time; i++)
        {
            var e = callbacks[i];
            if (e.Name is not ("slash_anycol" or "slash_anycol_new")) continue;
            if (e.Name == "slash_anycol_new") (bursts ??= [])[e.Index] = e;
            instances.Add((e.Time, unchecked((uint)e.Index * 17 + 623), e.Index));
        }
        foreach (var span in slashSpans)
        {
            if (span.Start > time) break;
            if (span.End <= time - lookback) continue;
            double visibleStart = Math.Max(span.Start, time - lookback);
            int firstTick = Math.Max(0, (int)Math.Ceiling((visibleStart - span.Start) * 60));
            int lastTick = Math.Min(span.TickCount - 1, (int)Math.Floor((time - span.Start) * 60));
            for (int tick = firstTick; tick <= lastTick; tick++)
            {
                double spawnTime = span.Start + tick / 60.0;
                uint seed = unchecked((uint)span.Index * 17u + (uint)tick * 65537u + 623u);
                instances.Add((spawnTime, seed, span.Index));
            }
        }
        if (instances.Count > 1)
        {
            instances.Sort(static (a, b) =>
            {
                int byTime = a.Time.CompareTo(b.Time);
                return byTime != 0 ? byTime : a.Index.CompareTo(b.Index);
            });
        }
        foreach (var slash in instances)
        {
            double life = closeTime?.Invoke(slash.Time) ?? 1;
            if (!(life > 0)) continue;
            double age = (time - slash.Time) / life;
            if (age < 0 || age >= 1) continue;
            double color = 573613;
            int count = 1;
            if (bursts != null && bursts.TryGetValue(slash.Index, out var burst))
            {
                color = burst.Value;
                count = burst.Repeat;
            }
            uint rgb = (uint)Math.Clamp(color == 573613 ? sampleSlashColorRgbAtTime(slash.Time) : color, 0, 16777215);
            float width = (float)(12 * (1 - age) * (1 - age));
            for (int i = 0; i < count; i++)
            {
                uint seed = unchecked(slash.Seed + (uint)i * 65537);
                lines.Add(new(new(-6, ParticleMotion.Hash(seed) * 180), new(326, ParticleMotion.Hash(seed + 1) * 180),
                    width, Color.RgbToBgr(rgb), 1, GimmickStages.BeforePlayfield,
                    rgb != 0 ? "inverse-destination-zero" : "alpha"));
            }
        }
    }

    public static IReadOnlyList<NativeFireworkBatch> FireworkBatches(double time,
        IReadOnlyList<CustomTimeline.Firework> fireworks, Func<double,bool,double> colorAt)
    {
        var groups = EvaluateFireworkGroups(time, fireworks, colorAt);
        if (groups.Count == 0) return [];
        var batches = new List<NativeFireworkBatch>(groups.Count);
        foreach (var group in groups)
        {
            List<NativeSpriteCommand> sprites = new(group.Rockets.Count + group.Fragments.Count);
            int order = 0;
            foreach (var r in group.Rockets)
                NativeBehaviorEmitter.AddSprite(sprites,ref order,"sp_sc_firework_star",r.X,r.Y,r.Size/14,r.Size/14,angle:-r.Angle);
            foreach (var f in group.Fragments)
                NativeBehaviorEmitter.AddSprite(sprites,ref order,"sp_sc_firework_particle",f.X,f.Y,frame:f.Frame);
            batches.Add(new((uint)Math.Clamp(group.Rgb,0,0xFFFFFF),sprites));
        }
        return batches;
    }

    public static IReadOnlyList<FireworkGroup> EvaluateFireworkGroups(
        double time,
        IReadOnlyList<CustomTimeline.Firework> fireworks,
        Func<double, bool, double> fireworkColorAt)
    {
        var visible = fireworks.Where(f => f.Launch <= time && time < f.Burst + 1.33704)
            .OrderBy(f => time < f.Burst ? 0 : 1)
            .ThenBy(f => time < f.Burst ? f.Launch : f.Burst)
            .ToArray();
        if (visible.Length == 0) return [];

        var groups = new List<FireworkGroup>();
        foreach (var group in visible.GroupBy(f => fireworkColorAt(time < f.Burst ? time : f.Burst, time >= f.Burst)))
        {
            var rockets = new List<FireworkRocketPose>();
            var fragments = new List<FireworkFragmentPose>();
            foreach (var f in group)
            {
                if (time < f.Burst)
                {
                    double progress = Math.Clamp((time - f.Launch) / Math.Max(.001, f.FlightEnd - f.Launch), 0, 1);
                    double q = progress * (2 - progress), size = 14 * (2 - q);
                    rockets.Add(new(X: f.X, Y: 190 + (f.Y - 190) * q, Size: size, Angle: -360 * q));
                }
                else
                {
                    double age = Math.Max(0, time - f.Burst);
                    for (uint i = 0; i < 30; i++)
                    {
                        uint seed = f.Seed + i * 3;
                        double angle = ParticleMotion.Hash(seed) * Math.PI * 2;
                        double speed = 2.8 + 2 * ParticleMotion.Hash(seed + 1);
                        int frame = Math.Min(3, (int)(ParticleMotion.Hash(seed + 2) * 4));
                        double distance = MaskedStarFieldState.FragmentDistance(age, speed);
                        fragments.Add(new(
                            f.X + Math.Cos(angle) * distance,
                            f.BurstY + Math.Sin(angle) * distance + MaskedStarFieldState.FragmentGravity(age),
                            frame));
                    }
                }
            }
            groups.Add(new(group.Key, rockets, fragments));
        }
        return groups;
    }
}
