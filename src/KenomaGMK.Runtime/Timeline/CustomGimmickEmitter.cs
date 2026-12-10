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
        void Rect(float x, float y, float w, float h, uint colorBgr, double alpha, string stage)
        {
            if (alpha > 0) rects.Add(new(new(x, y, w, h), colorBgr, (float)Math.Min(1, alpha), stage));
        }
        void Sprite(string name, float x, float y, float sx, float sy, double alpha, int frame,
            string stage, uint colorBgr = 0xFFFFFF, bool stretch = false, Vector4? clip = null)
        {
            if (alpha > 0)
                sprites.Add(new(name, new(x, y), new(sx, sy), 0, (float)Math.Min(1, alpha), frame, colorBgr, stage, 0, 0, false)
                { StretchToScreen = stretch, Clip = clip });
        }

        if (dfEnabled)
        {
            float pos = (float)readMod("df_sideline"), lineAlpha = (float)readMod("df_sideline_alpha");
            Sprite("sp_df_sideline", -1 + 114 * pos, 0, 1, 1, lineAlpha, 0, GimmickStages.BeforeRails);
            Sprite("sp_df_sideline", 320 - 114 * pos, 0, 1, 1, lineAlpha, 0, GimmickStages.BeforeRails);
            Rect(-1, -1, 322, 182, 0xFFFFFF, readMod("df_whitebg"), GimmickStages.BeforeRails);
            float top = (float)Math.Clamp(readMod("df_grid_top"), 0, 180);
            float bottom = (float)Math.Clamp(readMod("df_grid_bottom"), 0, 180);
            if (bottom > top && readMod("df_grid_alpha") > 0)
                Sprite("sp_df_grid", 0, 0, 1, 1, readMod("df_grid_alpha"), 0, GimmickStages.BeforeRails, stretch: true, clip: new(0, top, 320, bottom - top));
        }

        foreach (var ev in events)
        {
            double age = time - ev.TimeMs / 1000.0;
            if (age < 0) continue;
            if (dfEnabled && ev.Name == "df_sideline2" && age < .75)
            {
                float d = (float)Math.Sqrt(1 - Math.Pow(age / .75 - 1, 2));
                Sprite("sp_df_sideline", 90 * d, 0, 1, 1, 1 - d, 0, GimmickStages.BeforeRails, colorBgr: 0);
                Sprite("sp_df_sideline", 319 - 90 * d, 0, 1, 1, 1 - d, 0, GimmickStages.BeforeRails, colorBgr: 0);
            }
            foreach (var side in LoreleiSides.At(ev.Name, age))
                Sprite("sp_lorelei_sidething", (float)side.X, (float)side.Y, side.Direction, 1, side.Alpha, side.Frame, GimmickStages.BeforeRails);
        }

        if (stars != null)
        {
            int dummyOrder = 10000;
            foreach (bool mask in new[] { false, true })
                NativeBehaviorEmitter.EmitCustomStars(stars.At(time, mask), sprites, ref dummyOrder);
        }

        Rect(0, 0, 320, 180, 0xFFFFFF, readMod("wflash"), GimmickStages.Cover);
        int phase = ((int)Math.Floor(beat * 16) % 4 + 4) % 4;
        for (int i = 0; i < 4; i++)
            Sprite("sp_static", i is 1 or 2 ? 160 : 0, i >= 2 ? 90 : 0, 2.5f, 1.40625f, readMod("static"), (phase + i) % 4, GimmickStages.Cover);
        // 源画布按 sp_cover2、sp_cover3、sp_cover4(cover1) 依次以黑色底纹贴全屏。
        foreach (var (name, sprite) in new[] { ("cover2", "sp_cover2"), ("cover3", "sp_cover3"), ("cover1", "sp_cover4") })
            Sprite(sprite, 0, 0, 1, 1, readMod(name), 0, GimmickStages.Cover, colorBgr: 0, stretch: true);

        double? blipBirth = null;
        foreach (var cb in callbacks)
        {
            if (cb.Time > time) break;
            if (cb.Name == "sg_endblip") blipBirth = cb.Time;
            else if (cb.Name == "sg_endblip_destroy") blipBirth = null;
        }
        int blipOrder = 20000;
        NativeBehaviorEmitter.EmitEndBlip(blipBirth, time, sprites, rects, ref blipOrder);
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
            string cue = track.At(beat);
            if (string.IsNullOrWhiteSpace(cue)) continue;
            bool legacy = track.Id.Length == 0;
            string suffix = legacy ? "" : "_" + track.Id;
            double M(string key) => readMod(key + suffix);
            double alpha = M("textalp"), scale = M("textscale");
            if (alpha <= 0 || Math.Abs(scale) < .001 || Math.Abs(scale) > 1000) continue;
            float x = (float)(M("textX") + (legacy ? 0 : readMod("textX" + suffix + "b")));
            float y = (float)(M("textY") + (legacy ? 0 : readMod("textY" + suffix + "b")));
            int alignH = legacy ? 1 : CustomTextLayout.Mod3(M("textalignh"));
            int alignV = legacy ? 0 : CustomTextLayout.Mod3(M("textalignv"));
            var rows = CustomTextLayout.WrapLines(cue, legacy ? -1 : M("textmaxwidth") * 10, measure);
            var layout = CustomTextLayout.Create(x, y, (float)scale, (float)M("textrot"), lineHeight,
                legacy ? -1 : M("textsep"), rows.Count, alignV);
            float top = layout.Top, step = layout.Step;
            var matrix = layout.Matrix;
            uint rgb = (uint)Math.Clamp(M(legacy ? "textcolhex" : "textcolrgb"), 0, 16777215);
            uint bgr = Color.RgbToBgr(rgb);
            foreach (string row in rows)
            {
                output.Add(new(row, 0, top, font, 1, bgr, (float)alpha, alignH, GimmickStages.Gui) { Transform = matrix });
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
                    pose.Matrix, pose.Rgb, (float)pose.Alpha, item.LayerPriority);
    }

    public static void AppendSlashes(
        double time,
        IReadOnlyList<CustomTimeline.Callback> callbacks,
        IReadOnlyList<CustomTimeline.SlashSpan> slashSpans,
        Func<double, double> sampleSlashColorRgbAtTime,
        List<NativeLineCommand> lines,
        List<(double Time, uint Seed, int Index)>? scratch = null)
    {
        var instances = scratch ?? [];
        instances.Clear();
        for (int i = SortedSearch.LowerBound(callbacks, time - 1, static e => e.Time); i < callbacks.Count && callbacks[i].Time <= time; i++)
        {
            var e = callbacks[i];
            if (e.Name == "slash_anycol") instances.Add((e.Time, unchecked((uint)e.Index * 17 + 623), e.Index));
        }
        foreach (var span in slashSpans)
        {
            if (span.Start > time) break;
            if (span.End <= time - 1) continue;
            double visibleStart = Math.Max(span.Start, time - 1);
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
            double age = time - slash.Time;
            if (age < 0 || age >= 1) continue;
            uint rgb = (uint)Math.Clamp(sampleSlashColorRgbAtTime(slash.Time), 0, 16777215);
            float width = (float)(12 * (1 - age) * (1 - age));
            lines.Add(new(
                new(-6, ParticleMotion.Hash(slash.Seed) * 180),
                new(326, ParticleMotion.Hash(slash.Seed + 1) * 180),
                width, Color.RgbToBgr(rgb), 1, GimmickStages.BeforePlayfield,
                rgb != 0 ? "inverse-destination-zero" : "alpha"));
        }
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
