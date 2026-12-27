using System.Globalization;
using System.Numerics;
using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>
/// 将全部 19 种原生行为与自定义星体求值为公共绘制命令，
/// 统一 K/G 离线预烘焙状态与 NVS 实时 60 Hz 步进状态的输出几何、色相、裁剪与绘制顺序。
/// </summary>
public static class NativeBehaviorEmitter
{
    public readonly record struct BoxTarget(List<NativeSpriteCommand> Sprites, IReadOnlyDictionary<string, GimmickSpriteRequirement>? Specs);

    public readonly record struct MaskStarPose(double X, double Y, double Angle, double Alpha, bool Intro, double Age);
    public readonly record struct CenterRectPose(double Age, bool Red);
    public readonly record struct MaskSlashPose(double X1, double X2, double Age);
    public readonly record struct FireworkRocketPose(double X, double EndpointY, double Age);
    public readonly record struct FireworkFragmentPose(double X, double Y, double Direction, double Speed, double Age, int Frame);
    public readonly record struct InverseDustPose(double X, double Y, int Frame);
    public readonly record struct PlauditeDustPose(double X, double Y, double Alpha, int Frame, double Hue, bool Red, bool Front, float? BirthSaturation = null);
    public readonly record struct PictureCubePose(double X, double Y, int Frame);

    public static double Clamp01(double value) => Math.Clamp(value, 0, 1);
    public static double OutExpo(double value) => value <= 0 ? 0 : value >= 1 ? 1 : 1 - Math.Pow(2, -10 * value);

    public static void AddSprite(List<NativeSpriteCommand> output, ref int order, string name, double x, double y,
        double sx = 1, double sy = 1, double alpha = 1, int frame = 0, uint colorBgr = 0xFFFFFF,
        string stage = GimmickStages.Scene, double angle = 0, int depth = 0, bool stretchToScreen = false)
    {
        if (!double.IsFinite(x + y + sx + sy + alpha + angle) || alpha <= 0 || sx == 0 || sy == 0) return;
        output.Add(new(name, new((float)x, (float)y), new((float)sx, (float)sy), (float)angle, (float)alpha, frame,
            colorBgr, stage, depth, 0, false)
        {
            StretchToScreen = stretchToScreen,
            DrawOrder = ++order
        });
    }

    public static void AddBox(List<NativeSpriteCommand> output, IReadOnlyDictionary<string, GimmickSprite>? sprites,
        ref int order, string name, double x, double y, double width, double height,
        double alpha = 1, int frame = 0, uint colorBgr = 0xFFFFFF, string stage = GimmickStages.Scene)
    {
        if (sprites != null && sprites.TryGetValue(name, out var spec) && spec.Width > 0 && spec.Height > 0)
        {
            double sx = width / spec.Width, sy = height / spec.Height;
            AddSprite(output, ref order, name, x + spec.OriginX * sx, y + spec.OriginY * sy, sx, sy, alpha, frame, colorBgr, stage);
        }
        else if (x == 0 && y == 0 && Math.Abs(width - 320) < .01 && Math.Abs(height - 180) < .01)
        {
            AddSprite(output, ref order, name, 0, 0, 1, 1, alpha, frame, colorBgr, stage, stretchToScreen: true);
        }
    }

    public static void AddRect(List<NativeRectCommand> output, ref int order, double x, double y, double w, double h,
        uint colorBgr, double alpha = 1, string stage = GimmickStages.Scene, Matrix3x2? transform = null)
    {
        if (!double.IsFinite(x + y + w + h + alpha) || alpha <= 0) return;
        output.Add(new(new((float)x, (float)y, (float)w, (float)h), colorBgr, (float)alpha, stage)
        {
            DrawOrder = ++order,
            Transform = transform
        });
    }

    public static void AddText(List<NativeTextCommand> output, ref int order, string text, double x, double y,
        uint colorBgr = 0xFFFFFF, double alpha = 1, int align = 0, string font = "", double scale = 1,
        string stage = GimmickStages.Gui, float wrapWidth = 0, bool outline = false, uint outlineColorBgr = 0,
        Matrix3x2? transform = null, bool wordWrap = false)
    {
        if (!double.IsFinite(x + y + alpha + scale) || alpha <= 0 || scale == 0) return;
        output.Add(new(text, (float)x, (float)y, font, (float)scale, colorBgr, (float)alpha, align, stage)
        {
            WrapWidth = wrapWidth, WordWrap = wordWrap,
            Outline = outline,
            OutlineColorBgr = outlineColorBgr,
            DrawOrder = ++order,
            Transform = transform
        });
    }

    public static void EmitEndBlip(double? birthSeconds, double seconds,
        List<NativeSpriteCommand> sprites, List<NativeRectCommand> rects, ref int order, string stage = GimmickStages.Gui)
    {
        if (birthSeconds is not { } birth) return;
        double age = seconds - birth;
        if (age < 0) return;
        AddRect(rects, ref order, 0, 0, 320, 180, 0, 1, stage);
        double scale = age >= 1 ? 0 : 10 * Math.Pow(2, -10 * age);
        if (scale > 0)
            AddSprite(sprites, ref order, "sp_sg_endblip", 160, 90, 10, scale, stage: stage);
    }

    public static void ApplyResetAnimation(GimmickBehaviorDefinition animation, double seconds, double resetSeconds,
        List<NativeSpriteCommand> sprites)
    {
        string target = animation.Text("sprite", "");
        int frame = GimmickStageEmitter.EvaluateResetAnimationFrame(animation, seconds, resetSeconds);
        for (int i = 0; i < sprites.Count; i++)
            if (sprites[i].Sprite == target)
                sprites[i] = sprites[i] with { Frame = frame };
    }

    public static void EmitLyricSprite(PersistentSpriteTextState.Pose? pose, List<NativeSpriteCommand> sprites, ref int order)
    {
        if (pose == null) return;
        AddSprite(sprites, ref order, "sp_lastwish_text", 160, 90, 1, pose.ScaleY, pose.Alpha, pose.Frame, stage: GimmickStages.Gui);
    }

    public static void EmitTargetTrack(GimmickDefinition? definition, Func<string, double> mod,
        List<NativeSpriteCommand> sprites, List<NativeTextCommand> texts, ref int order)
    {
        double trackAlpha = mod("track_alpha");
        AddText(texts, ref order, "YOU", 99, 1 + mod("sekaisen_arrow_point") * 1.53, alpha: trackAlpha, align: 2);
        AddText(texts, ref order, "TARGET", 99, 1 + mod("sekaisen_target_point") * 1.53, alpha: trackAlpha, align: 2);
        AddBox(sprites, definition?.Sprites, ref order, "sp_cg_train", 0, 0, 320, 180, mod("eo_endcg"), stage: GimmickStages.Gui);
    }

    public static void EmitPriceDialogue(
        GimmickDefinition definition,
        Func<string, double> mod,
        IReadOnlyList<double> fruits,
        double banana,
        int? bodyIndex,
        double fallingY,
        double fallingAlpha,
        List<NativeSpriteCommand> sprites,
        List<NativeTextCommand> texts,
        ref int order, bool bodyAbovePrices = false)
    {
        AddSprite(sprites, ref order, "sp_af2024_multi_dialogue", 160, 78, 1, mod("dialogue_size"));
        var table = definition.DialogueTable;
        if (PriceDialogueState.Index(mod("dialogue_id"), table.Count) is { } selected)
            AddText(texts, ref order, table[selected].Sender + " says:", 35, 49, alpha: mod("text_alpha"), stage: GimmickStages.Scene);

        double px = mod("fruitmemoryx");
        AddSprite(sprites, ref order, "sp_af2024_fruitmemory", px, 35, stage: GimmickStages.Gui);
        double[] prices = [fruits[0], banana, fruits[1], fruits[2], fruits[3]];
        double[] offsets = [51, 51, 44, 51, 31];
        for (int row = 0; row < 5; row++)
            AddText(texts, ref order, "$" + PriceDialogueState.Format(prices[row]), px + offsets[row], 54 + row * 10);

        void Body(ref int drawOrder)
        {
            if (bodyIndex is { } idx && idx >= 0 && idx < table.Count)
                AddText(texts, ref drawOrder, table[idx].Text, 160, 63, alpha: mod("text_alpha"), align: 1, wrapWidth: 248);
        }
        if (!bodyAbovePrices) Body(ref order);

        if (fallingAlpha > 0 && double.IsFinite(fallingY))
        {
            for (int lane = 0; lane < 4; lane++)
            {
                double price = lane == 1 ? banana : fruits[lane];
                AddText(texts, ref order, PriceDialogueState.Format(price), 126 + 23 * lane, fallingY,
                    alpha: fallingAlpha, align: 1, scale: .75);
            }
        }
        if (bodyAbovePrices) Body(ref order);
    }

    public static void EmitSideStarField(
        GimmickDefinition? definition,
        double sgBgAlpha,
        double checkerOffset,
        double checkerSpriteHeight,
        IEnumerable<SideStarFieldState.Pose> stars,
        bool hasProxies,
        double? endBlipBirth,
        double seconds,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        ref int order)
    {
        EmitSideBackground(definition,sgBgAlpha,checkerOffset,checkerSpriteHeight,sprites,ref order);
        EmitSideStars(stars,hasProxies,sprites,ref order);
        EmitEndBlip(endBlipBirth, seconds, sprites, rects, ref order);
    }

    public static void EmitSideBackground(GimmickDefinition? definition,double sgBgAlpha,double checkerOffset,double checkerSpriteHeight,
        List<NativeSpriteCommand> sprites,ref int order)
    {
        AddBox(sprites, definition?.Sprites, ref order, "sp_stargazers_bg", 0, 0, 320, 180,
            sgBgAlpha * .5, stage: GimmickStages.AfterJacket);
        double checkerHeight = checkerSpriteHeight > 0 ? checkerSpriteHeight : 180;
        double cy = ((checkerOffset % checkerHeight) + checkerHeight) % checkerHeight - checkerHeight;
        for (; cy < 180; cy += checkerHeight)
            AddSprite(sprites, ref order, "sp_stargazers_checkers", 0, cy, stage: GimmickStages.AfterJacket);

    }

    public static void EmitSideStars(IEnumerable<SideStarFieldState.Pose> stars,bool hasProxies,List<NativeSpriteCommand> sprites,ref int order)
    {
        foreach (var p in stars)
        {
            if (p.FromSpawner && hasProxies) continue;
            AddSprite(sprites, ref order, "sp_sg_star", p.X, p.Y, alpha: p.Alpha, frame: p.Frame,
                colorBgr: Color.HsvToBgr(p.Hue, 128d / 255),
                stage: p.FromSpawner ? GimmickStages.EarlyGui : GimmickStages.Gui, angle: p.Angle);
        }
    }

    public static void EmitCustomStars(IEnumerable<CustomStarTimeline.Pose> stars, List<NativeSpriteCommand> sprites, ref int order)
    {
        foreach (var star in stars)
        {
            uint bgr = star.Mask ? 0xFFFFFFu : Color.LerpRgbHsv(star.Top, star.Bottom, (float)(star.Y / 185.0)).ToBgr();
            AddSprite(sprites, ref order, "sp_sk_star", star.X, star.Y, alpha: star.Alpha, frame: star.Frame,
                colorBgr: bgr, stage: star.Mask ? GimmickStages.Mask : GimmickStages.Background);
        }
    }

    public static void EmitInstructionPanel(
        double? endBlipBirth,
        double seconds,
        string device,
        IReadOnlyList<string> labels,
        IReadOnlyList<int> icons,
        bool coverDestroyed,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        List<NativeTextCommand> texts,
        ref int order, string blipStage = GimmickStages.Gui)
    {
        EmitEndBlip(endBlipBirth, seconds, sprites, rects, ref order, blipStage);
        for (int lane = 0; lane < 4; lane++)
        {
            if (device == "keyboard")
            {
                string label = (lane < labels.Count ? labels[lane] : "").ToUpperInvariant();
                AddText(texts, ref order, label, 126 + 23 * lane, 150);
            }
            else
            {
                int frame = lane < icons.Count ? icons[lane] : lane;
                AddSprite(sprites, ref order, device == "playstation" ? "sp_ds_inputs" : "sp_sd_inputs",
                    126 + 23 * lane, 150, frame: frame, stage: GimmickStages.Gui);
            }
        }
        if (!coverDestroyed)
            AddSprite(sprites, ref order, "sp_tutorial_coverhideui", 0, 0, stage: GimmickStages.Cover);
    }

    public static void EmitSpriteDialogue(
        GimmickDefinition definition,
        Func<string, double> mod,
        bool pictureVisible,
        int pictureFrame,
        IEnumerable<double> pulseAgesSeconds,
        IEnumerable<PictureCubePose> cubes,
        List<NativeSpriteCommand> sprites,
        ref int order)
    {
        if (pictureVisible)
            AddSprite(sprites, ref order, "sp_pictured_2_pics", 0, 0, frame: pictureFrame, stage: GimmickStages.Background);
        AddSprite(sprites, ref order, "sp_pictured_3_holdguard", 0, 144, alpha: mod("3_pinkbg_alph"));
        double size = mod("2_dialbox_size"), circles = mod("2_dialbox_circles");
        AddSprite(sprites, ref order, "sp_pictured_2_dialbox", 160, 170, size, size);
        if (circles > -1)
        {
            for (int i = 0; i < 12; i++) AddSprite(sprites, ref order, "sp_pictured_2_circ", 89 + 12 * i, 170, size, size);
            for (int i = 1; i < circles + 1 && i <= 4096; i++)
                AddSprite(sprites, ref order, "sp_pictured_2_circ", 89 + 12 * (i - 1), 170, size, size, frame: 1);
        }
        if (definition.SourceTextTables.TryGetValue("pictured-dialbox", out var speech))
        {
            int speechIndex = (int)mod("2_dialbox_speech") - 1;
            if (speechIndex >= 0 && speechIndex < speech.Length)
            {
                string text = speech[speechIndex] ?? "";
                double pen = 186 - text.Sum(static c => c is ' ' or ',' ? 3 : 4) / 2d;
                foreach (char letter in text)
                {
                    if (letter != ' ') AddSprite(sprites, ref order, "sp_pictured_font", pen, 167, frame: letter - 32);
                    pen += letter is ' ' or ',' ? 3 : 4;
                }
            }
        }
        foreach (double age in pulseAgesSeconds)
        {
            if (age < 0 || age >= 1d / 3) continue;
            double ticks = Math.Floor(age * 60) + 1, alpha = 1 - .06 * ticks;
            AddSprite(sprites, ref order, "sp_pictured_2_pulsar", 80 - 2 * ticks, 166, alpha: alpha);
            AddSprite(sprites, ref order, "sp_pictured_2_pulsar", 228 + 2 * ticks, 166, alpha: alpha);
        }
        double speechFrame = mod("1_speech");
        if (double.IsFinite(speechFrame))
        {
            int count = definition.Sprites.GetValueOrDefault("sp_pictured_1_speech")?.EffectiveFrameCount ?? 0;
            if (count > 0) speechFrame = (speechFrame % count + count) % count;
            AddSprite(sprites, ref order, "sp_pictured_1_speech", 160, 90, frame: (int)Math.Floor(speechFrame));
        }
        foreach (var cube in cubes)
            AddSprite(sprites, ref order, "sp_pictured_pixel", cube.X, cube.Y, frame: cube.Frame);
        AddSprite(sprites, ref order, "sp_pictured_wipe", 0, 0, alpha: mod("c_flash"));
    }

    public static void EmitOperationConsole(
        GimmickDefinition? definition,
        GimmickBehaviorDefinition behavior,
        Func<string, double> mod,
        IReadOnlyList<int> activeCommandIndices,
        IReadOnlyList<NativeEffectEvent> events,
        double timeMs,
        bool emitHoldOverlay,
        List<NativeSpriteCommand> sprites,
        List<NativeTextCommand> texts,
        ref int order)
    {
        EmitConsoleScene(definition,behavior,mod,activeCommandIndices,events,timeMs,sprites,texts,ref order);
        EmitConsoleBackdrop(behavior,events,timeMs,sprites,ref order);
        if (emitHoldOverlay) EmitConsoleHold(events,timeMs,mod,sprites,ref order);
    }

    public static void EmitConsoleScene(GimmickDefinition? definition,GimmickBehaviorDefinition behavior,Func<string,double> mod,
        IReadOnlyList<int> activeCommandIndices,IReadOnlyList<NativeEffectEvent> events,double timeMs,
        List<NativeSpriteCommand> sprites,List<NativeTextCommand> texts,ref int order, string stage = GimmickStages.Scene)
    {
        var data = definition?.Console;
        if (data == null) return;
        int bar = (int)mod("sm_bar_show") - 1;
        bool outlined = behavior.Flag("outlineText");
        string font = behavior.Text("font", "fnt_stopmotion");

        if (bar >= 0 && bar < data.BarColors.Length)
        {
            uint color = data.BarColors[bar];
            AddSprite(sprites, ref order, "sp_stopmotion_opbar", 98, 65, stage: stage, colorBgr: color);
            AddSprite(sprites, ref order, "sp_stopmotion_opbar", 98, 65, 1, mod("sm_bar_progress"), stage: stage, colorBgr: color, frame: 1);
            if (bar < data.BarTexts.Length)
                AddText(texts, ref order, data.BarTexts[bar], 210, 136, color, 1, 0, font, 1, stage, 40, outlined, 0, wordWrap: true);
            AddText(texts, ref order, (mod("sm_bar_progress") * 100).ToString("F2", CultureInfo.InvariantCulture) + "%",
                97, 158, color, 1, 2, font, 1, stage, 0, outlined, 0);
        }

        if (behavior.Flag("commands"))
        {
            foreach (var cmd in OperationConsoleState.Commands(data, activeCommandIndices))
                AddText(texts, ref order, cmd.Text, 3, cmd.Y, 0x00FF00, 1, 0, font, 1, stage);

        }
        if (behavior.Flag("grave"))
        {
            foreach (var e in events)
            {
                if (e.Name != "self_gravefg" || e.TimeMs > timeMs) continue;
                double scale = 1.2 - .2 * OutExpo((timeMs - e.TimeMs) / 8000.0);
                AddSprite(sprites, ref order, "sp_self_grave", 0, 90, .25, .25 * scale, stage: stage);
            }
        }
    }

    public static void EmitConsoleBackdrop(GimmickBehaviorDefinition behavior,IReadOnlyList<NativeEffectEvent> events,double timeMs,
        List<NativeSpriteCommand> sprites,ref int order, string stage = GimmickStages.BeforeNotes)
    {
        if (behavior.Flag("commands") && OperationConsoleState.HasEvent(events,timeMs,"storycheck1") &&
            !OperationConsoleState.HasEvent(events,timeMs,"storycheck2"))
            AddSprite(sprites,ref order,"bg_placeholder",0,0,stage:stage);
    }

    public static void EmitConsoleHold(IReadOnlyList<NativeEffectEvent> events,double timeMs,Func<string,double> mod,
        List<NativeSpriteCommand> sprites,ref int order)
    {
        if (!OperationConsoleState.HasEvent(events,timeMs,"storycheck1"))
            AddSprite(sprites,ref order,"sp_holdnote_overlay_stopmotion",0,0,stage:GimmickStages.BeforeNotes);
        else if (OperationConsoleState.HasEvent(events,timeMs,"storycheck2"))
            AddSprite(sprites,ref order,"sp_holdnote_overlay",0,0,alpha:mod("holdoverlayalpha"),stage:GimmickStages.BeforeNotes);
    }

    internal static void CenterRect(GimmickDefinition? definition, CenterRectPose r, List<NativeSpriteCommand> sprites, ref int order)
    {
        var specs=definition?.Sprites;
        if (r.Age < 0 || r.Age >= 1) return;
        double e = OutExpo(r.Age), w = 161 * e, h = 91 * e;
        int frame = (int)Math.Round(1 + 4 * (1 - e), MidpointRounding.ToEven);
        string name = r.Red ? "sp_sc_centerrect_red" : "sp_sc_centerrect_black";
        if (specs != null && specs.TryGetValue(name, out var sp) && sp.EffectiveFrameCount > 0)
        {
            frame = Math.Clamp(frame, 0, sp.EffectiveFrameCount - 1);
            // 6222: both 16x16 sprites use 5px nine-slice margins. Frame n is a
            // solid n-pixel outline with a transparent center, not a scaled bitmap.
            if (sp is { Width: 16, Height: 16, EffectiveFrameCount: 6 } &&
                specs.TryGetValue("sp_pixel", out var pixel) && pixel is { Width: 1, Height: 1 })
            {
                double x = 160 - w, y = 90 - h;
                double dx = Math.Min(w, frame), dy = Math.Min(h, frame);
                uint color = r.Red ? 0x0000FFu : 0u;
                AddBox(sprites, specs, ref order, "sp_pixel", x, y, 2*w, dy, colorBgr: color, stage: GimmickStages.BehindMask);
                AddBox(sprites, specs, ref order, "sp_pixel", x, 90+h-dy, 2*w, dy, colorBgr: color, stage: GimmickStages.BehindMask);
                AddBox(sprites, specs, ref order, "sp_pixel", x, y+dy, dx, 2*(h-dy), colorBgr: color, stage: GimmickStages.BehindMask);
                AddBox(sprites, specs, ref order, "sp_pixel", 160+w-dx, y+dy, dx, 2*(h-dy), colorBgr: color, stage: GimmickStages.BehindMask);
                return;
            }
        }
        AddBox(sprites, specs, ref order, name, 160 - w, 90 - h, w * 2, h * 2, frame: frame, stage: GimmickStages.BehindMask);
    }

    internal static void MaskStar(MaskStarPose s, List<NativeSpriteCommand> sprites, ref int order)
    {
        if (s.Alpha <= 0) return;
        AddSprite(sprites, ref order, "sp_sc_firework_star", s.X, s.Y, alpha: s.Alpha, angle: s.Angle, stage: GimmickStages.Mask);
        if (s.Intro)
        {
            double scale = 1.5 - .5 * Clamp01(s.Age / .5);
            AddSprite(sprites, ref order, "sp_sc_firework_star", s.X, s.Y, scale, scale,
                s.Alpha * .5, angle: s.Angle, stage: GimmickStages.Mask);
        }
    }

    internal static void MaskSlash(MaskSlashPose slash, List<NativeLineCommand> lines, ref int order)
    {
        if (slash.Age < 0 || slash.Age >= 1) return;
        float w = (float)(12 * Math.Pow(1 - slash.Age, 2));
        if (w > 0)
            lines.Add(new(new((float)slash.X1, -10), new((float)slash.X2, 190), w, 0xFFFFFF, 1, GimmickStages.Mask)
            { DrawOrder = ++order });
    }

    internal static void MaskRocket(FireworkRocketPose fw, List<NativeSpriteCommand> sprites, ref int order)
    {
        if (fw.Age < 0 || fw.Age >= MaskedStarFieldState.RocketTicks / 60d) return;
        double t = Clamp01(fw.Age / .34), quad = t * (2 - t);
        AddSprite(sprites, ref order, "sp_sc_firework_star", fw.X, 190 + (fw.EndpointY - 190) * quad,
            2 - quad, 2 - quad, angle: 360 * quad, stage: GimmickStages.MaskInvert);
    }

    internal static void MaskFragment(FireworkFragmentPose fragment, List<NativeSpriteCommand> sprites, ref int order)
    {
        if (fragment.Age < 0) return;
        double dist = MaskedStarFieldState.FragmentDistance(fragment.Age, fragment.Speed);
        double x = fragment.X + Math.Cos(fragment.Direction) * dist;
        double y = fragment.Y - Math.Sin(fragment.Direction) * dist + MaskedStarFieldState.FragmentGravity(fragment.Age);
        if (y < 180)
            AddSprite(sprites, ref order, "sp_sc_firework_particle", x, y, frame: fragment.Frame, stage: GimmickStages.MaskInvert);
    }

    public static void EmitMaskedStarField(
        GimmickDefinition? definition,
        Func<string, double> mod,
        bool[]? checkerPixels,
        IEnumerable<CenterRectPose> centerRects,
        IEnumerable<MaskStarPose> stars,
        IEnumerable<MaskSlashPose> slashes,
        IEnumerable<FireworkRocketPose> fireworks,
        IEnumerable<FireworkFragmentPose> fragments,
        IEnumerable<InverseDustPose> inverseDust,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        List<NativeLineCommand> lines,
        ref int order)
    {
        foreach (var d in inverseDust)
            AddSprite(sprites, ref order, "pt_diamonddust", d.X, d.Y, frame: d.Frame, stage: GimmickStages.SceneInvert);

        double checkerAlpha = mod("lasthours_checker_alpha");
        if (checkerPixels != null && checkerAlpha > 0)
        {
            foreach(var (x,y) in MaskedStarFieldState.FilledCells(checkerPixels))
                AddRect(rects, ref order, x * 8, y * 8, 8, 8, 255, checkerAlpha, GimmickStages.BehindMask);
        }

        foreach (var r in centerRects) CenterRect(definition,r,sprites,ref order);

        // 无星体存活时遮罩仍为不透明黑底，避免透出底层房间。
        AddRect(rects, ref order, 0, 0, 320, 180, 0, 1, GimmickStages.Mask);
        AddSprite(sprites, ref order, "sp_scmask_town", 0, 0, alpha: mod("chorus_town_alpha"), stage: GimmickStages.Mask);
        AddSprite(sprites, ref order, "sp_scmask_buildup", 0, 0, alpha: mod("buildup_cutin_alpha"),
            frame: (int)mod("buildup_cutin_frame"), stage: GimmickStages.Mask);
        AddSprite(sprites, ref order, "sp_scmask_alli", 50, 102, alpha: mod("chorus_satalli_alpha"), stage: GimmickStages.Mask);
        AddSprite(sprites, ref order, "sp_scmask_sat", 213, 97, alpha: mod("chorus_satalli_alpha"), stage: GimmickStages.Mask);
        AddSprite(sprites, ref order, "sp_self_stargazing", 0, 0, alpha: mod("stargaze_mask_sat_alpha"), frame: 1, stage: GimmickStages.Mask);
        AddSprite(sprites, ref order, "sp_self_stargazing_tsuki", 160, 0, alpha: mod("stargaze_mask_tsuki_alpha"), frame: 1, stage: GimmickStages.Mask);

        foreach (var s in stars) MaskStar(s,sprites,ref order);

        foreach (var slash in slashes) MaskSlash(slash,lines,ref order);

        foreach (var fw in fireworks) MaskRocket(fw,sprites,ref order);

        foreach (var fragment in fragments) MaskFragment(fragment,sprites,ref order);
    }

    public static void EmitGridSides(
        GimmickDefinition? definition,
        GimmickBehaviorDefinition behavior,
        Func<string, double> mod,
        IReadOnlyList<NativeEffectEvent> events,
        double timeMs,
        bool useLineAlphaMod,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        ref int order)
    {
        EmitGridBase(definition, behavior, mod, useLineAlphaMod, sprites, rects, ref order);
        string sideSprite = behavior.Text("sides", "sp_lorelei_sidething");
        foreach (var e in events)
        {
            double age = (timeMs - e.TimeMs) / 1000.0;
            if (e.Name == "df_sideline2") EmitGridFlash(definition?.Sprites, age, sprites, ref order);
            if (definition?.Callbacks.ContainsKey(e.Name) != true)
                EmitLoreleiSide(sideSprite, e.Name, age, sprites, ref order);
        }
    }

    public static void EmitGridBase(GimmickDefinition? definition, GimmickBehaviorDefinition? behavior,
        Func<string,double> mod, bool useLineAlphaMod, List<NativeSpriteCommand> sprites, List<NativeRectCommand> rects, ref int order)
    {
        var specs = definition?.Sprites;
        double lineAlpha = useLineAlphaMod ? mod("df_sideline_alpha") : 1;
        double left = -1 + mod("df_sideline") * 114, right = 320 - mod("df_sideline") * 114;
        GridLine(specs, sprites, ref order, left, lineAlpha);
        GridLine(specs, sprites, ref order, right, lineAlpha);
        if (behavior != null) AddBox(sprites, specs, ref order, behavior.Text("mountain", "sp_lorelei_mountain"), 0, 0, 320, 180,
            mod("lr_mountain_bg"), stage: GimmickStages.BeforeRails);
        if (mod("df_whitebg") > 0)
            AddRect(rects, ref order, -1, -1, 322, 182, behavior?.Flag("redBackground") == true ? 255u : 0xFFFFFFu, mod("df_whitebg"), GimmickStages.BeforeRails);
        float top = (float)Math.Clamp(mod("df_grid_top"), 0, 180), bottom = (float)Math.Clamp(mod("df_grid_bottom"), 0, 180);
        if (bottom > top && mod("df_grid_alpha") > 0)
        {
            int before = sprites.Count;
            AddBox(sprites, specs, ref order, behavior?.Text("grid", "sp_df_grid") ?? "sp_df_grid", 0, 0, 320, 180,
                mod("df_grid_alpha"), colorBgr: behavior == null ? CustomTimeline.SwapColor(mod("df_grid_col")) : 0xFFFFFFu,
                stage: GimmickStages.BeforeRails);
            if (sprites.Count > before)
                sprites[^1] = sprites[^1] with { Clip = new(0, top, 320, bottom - top) };
        }
    }

    static void GridLine(IReadOnlyDictionary<string,GimmickSprite>? specs, List<NativeSpriteCommand> sprites,
        ref int order, double x, double alpha, uint color = 0xFFFFFF)
    {
        if (specs?.ContainsKey("sp_df_sideline") == true)
            AddBox(sprites, specs, ref order, "sp_df_sideline", x, 0, 1, 180, alpha, colorBgr: color, stage: GimmickStages.BeforeRails);
        else AddSprite(sprites, ref order, "sp_df_sideline", x, 0, alpha: alpha, colorBgr: color, stage: GimmickStages.BeforeRails);
    }

    public static void EmitGridFlash(IReadOnlyDictionary<string,GimmickSprite>? specs, double age,
        List<NativeSpriteCommand> sprites, ref int order)
    {
        if (age < 0 || age >= .75) return;
        double t = age / .75, amount = Math.Sqrt(1 - (t - 1) * (t - 1));
        GridLine(specs, sprites, ref order, 90 * amount, 1 - amount, 0);
        GridLine(specs, sprites, ref order, 319 - 90 * amount, 1 - amount, 0);
    }

    public static void EmitLoreleiSide(string sprite, string callback, double age, List<NativeSpriteCommand> sprites, ref int order)
    {
        foreach (var side in LoreleiSides.At(callback, age))
            AddSprite(sprites, ref order, sprite, side.X, side.Y, side.Direction, 1, side.Alpha, side.Frame, stage: GimmickStages.BeforeRails);
    }

    public static void EmitObjectParticles(GimmickParticleEmitter emitter,IReadOnlyList<DustParticle> births,
        double time,List<NativeSpriteCommand> sprites,ref int order)
    {
        for(int i=SortedSearch.LowerBound(births,time-emitter.Lifetime,static p=>p.Time);i<births.Count && births[i].Time<=time;i++)
        {
            var p=births[i];
            if(time>=p.Death) continue;
            double age=time-p.Time;
            AddSprite(sprites,ref order,emitter.Sprite,p.X+p.Vx*(float)age*60,p.Y+p.Vy*(float)age*60,
                alpha:1-age/p.Life,frame:p.Frame,colorBgr:Color.HsvToBgr(p.Hue,p.Saturation),stage:GimmickStages.BeforeJacket);
        }
    }

    public static void EmitNativeSlashes(string type, IReadOnlyList<NativeEffectEvent> events, double timeMs,
        List<NativeLineCommand> lines, ref int order)
    {
        double color=NativeLorelei.Palette[0];
        double time=timeMs/1000;
        var births=new List<CustomTimeline.LoreleiSlash>();
        foreach(var e in events)
        {
            if(e.TimeMs>timeMs || e.Name is not ("lr_slash" or "lr_slash_color")) continue;
            // Palette changes survive the one-second drawing window.
            if(timeMs-e.TimeMs>=1000 && !(type=="palette-slash" && e.Name=="lr_slash_color")) continue;
            NativeLorelei.AddBirth(type,e.Name,e.SourceOrder,e.TimeMs/1000,e.DurationMs/1000,ref color,births,50000);
        }
        NativeLorelei.AppendLines(births,0,births.Count,time,lines,ref order);
    }

    public static void EmitMultiplyJacket(
        GimmickDefinition? definition,
        GimmickBehaviorDefinition behavior,
        int latchedVariantIndex,
        Func<string, double> mod,
        List<NativeSpriteCommand> sprites,
        ref int order, int? atlasFrames = null)
    {
        var variants = behavior.SpriteLists.GetValueOrDefault("variants");
        string sprite;
        int index;
        if (variants != null)
        {
            index = latchedVariantIndex;
            if (index == (int)behavior.Number("skipIndex", -1) || index < 0 || index >= variants.Length) return;
            sprite = variants[index];
            index = 0;
        }
        else
        {
            sprite = behavior.Sprite("atlas");
            double raw = mod(behavior.Mods.GetValueOrDefault("frame", ""));
            if (!double.IsFinite(raw)) return;
            int count = atlasFrames ?? (definition?.Sprites.TryGetValue(sprite, out var spec) == true ? spec.EffectiveFrameCount : 0);
            double whole = Math.Floor(raw);
            index = count > 0 ? (int)((whole % count + count) % count) : (int)whole;
        }
        int before=sprites.Count;
        AddBox(sprites, definition?.Sprites, ref order, sprite,
            behavior.Number("x", 0), behavior.Number("y", 0), behavior.Number("width", 320), behavior.Number("height", 180),
            frame: index, stage: GimmickStages.Multiply);
        if(sprites.Count!=before) sprites[^1]=sprites[^1] with { LinearSampling=behavior.Flag("linear",true) };
    }

    public static void EmitJacketParticles(
        GimmickBehaviorDefinition? behavior,
        IEnumerable<PlauditeDustPose> particles,
        IReadOnlyList<NativeEffectEvent> events,
        double timeMs,
        double endingParticleTimeSeconds,
        double transitionSeconds,
        Func<string, double> mod,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        List<NativeLineCommand> lines,
        ref int order, bool emitSlashes = true, bool emitEnding = true)
    {
        double seconds = timeMs / 1000.0;
        double rainbow = Clamp01(mod("rainbow")), invertAlpha = mod("plaudite_sect7bg");
        foreach (var p in particles)
        {
            string stage = p.Front ? GimmickStages.AfterJacket : GimmickStages.Background;
            AddSprite(sprites, ref order, "pt_diamonddust", p.X, p.Y, alpha: p.Alpha, frame: p.Frame,
                colorBgr: p.Red ? 255 : Color.HsvToBgr(p.Hue, p.BirthSaturation ?? rainbow), stage: stage);
            AddSprite(sprites, ref order, "pt_invertdiamond", p.X, p.Y, alpha: invertAlpha, frame: p.Frame, stage: stage);
        }
        foreach (var e in events)
        {
            double age = (timeMs - e.TimeMs) / 1000.0;
            if (age < 0) continue;
            if (emitSlashes && age < 1 && e.Name is ("plaudite_slash_saturday" or "plaudite_slash_dawn" or "plaudite_slash_neutral"))
            {
                uint seed = unchecked((uint)e.VisualSeed * 65537 + 9127);
                lines.Add(new(
                    new(-6, (float)(ParticleMotion.Hash(seed) * 180)),
                    new(326, (float)(ParticleMotion.Hash(seed + 1) * 180)),
                    (float)(12 * Math.Pow(1 - age, 2)),
                    e.Name == "plaudite_slash_saturday" ? 14418175u : e.Name == "plaudite_slash_dawn" ? 16711731u : 0,
                    1,
                    e.Name == "plaudite_slash_neutral" ? GimmickStages.AfterJacket : GimmickStages.Background,
                    e.Name == "plaudite_slash_neutral" ? "alpha" : "inverse-destination-zero")
                { DrawOrder = ++order });
            }
            if (emitEnding && e.Name == "plaudite_ending_event" && age < 7)
            {
                double eased = OutExpo(age / 4), alpha = age < 3 ? 1 : 1 - (age - 3) / 4;
                AddSprite(sprites, ref order, "sp_plaudite_finalplay1", 114 - 45 * eased, 6 * eased, alpha: alpha, stage: GimmickStages.Gui);
                AddSprite(sprites, ref order, "sp_plaudite_finalplay2", 114 + 37 * eased, 82 - 5 * eased, alpha: alpha, stage: GimmickStages.Gui);
            }
        }
        if (!emitEnding) return;
        if (seconds >= endingParticleTimeSeconds)
        {
            AddRect(rects, ref order, 0, 0, 320, 180, 0xFFFFFF, 1, GimmickStages.Scene);
            double age = seconds - endingParticleTimeSeconds;
            if (age < 2)
                lines.Add(new(new(-8, 109), new(328, 65), (float)(12 * Math.Pow(1 - age / 2, 2)), 0, 1, GimmickStages.Scene)
                { DrawOrder = ++order });
        }
        double transition = transitionSeconds + 1;
        if (seconds >= transition)
        {
            double age = Clamp01(seconds - transition);
            AddSprite(sprites, ref order, "sp_transition_diamond", 160, 90,
                1 + 319 * (1 - Math.Pow(1 - age, 2)), 1 + 179 * (1 - Math.Pow(1 - age, 2)),
                stage: GimmickStages.Cover, angle: 360 * OutExpo(age));
        }
    }

    public static void EmitDesktop(
        GimmickDefinition? definition,
        double beat,
        string difficulty,
        float nativeFontLineHeight,
        Func<string, double> mod,
        string clockText,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        List<NativeTextCommand> texts,
        List<NativeSurfaceCommand> surfaces,
        ref int order)
    {
        if (definition?.Desktop is not { } d) return;
        var specs = definition.Sprites;
        AddRect(rects, ref order, 0, 0, 320, 180, 0, 1, "desktop");
        AddBox(sprites, specs, ref order, string.IsNullOrEmpty(d.Desktop) ? "sp_desktop" : d.Desktop, 0, 0, 320, 180, stage: "desktop");
        if (beat > 276 && beat < 279)
            AddBox(sprites, specs, ref order, d.Cameo ?? "sp_shaq", 172, 73, 30, 35, stage: "desktop");
        AddText(texts, ref order, clockText, 316, 176 - nativeFontLineHeight * .25f, 0, 1, 2, "", .5, "desktop");

        string title = d.WindowTitles.Length > 0
            ? d.WindowTitles[Math.Min(d.WindowTitles.Length - 1, (int)(ParticleMotion.Hash(8266) * d.WindowTitles.Length))]
            : "";
        float flash = (float)mod("wflash");
        foreach (var w in NativeDesktopState.Windows(beat, difficulty, mod))
        {
            var matrix = Matrix3x2.CreateTranslation(-160, -90)
                * Matrix3x2.CreateScale((float)w.ScaleX, (float)w.ScaleY)
                * Matrix3x2.CreateRotation((float)(-w.Angle * Math.PI / 180))
                * Matrix3x2.CreateTranslation((float)w.X, (float)w.Y);
            AddRect(rects, ref order, 0, 0, 320, 180, 0, 1, "desktop", matrix);
            surfaces.Add(new("application", matrix, new(0, 0, 320, 180), 1, "desktop") { DrawOrder = ++order });
            Vector2 anchor = Vector2.Transform(Vector2.Zero, matrix);
            AddSprite(sprites, ref order, string.IsNullOrEmpty(d.WindowFrame) ? "sp_window320" : d.WindowFrame,
                anchor.X, anchor.Y, w.ScaleX, w.ScaleY, stage: "desktop", angle: w.Angle);
            AddRect(rects, ref order, 0, 0, 320, 180, 0xFFFFFF, flash, "desktop", matrix);
            AddText(texts, ref order, title, 1, -11, 0, 1, 0, "", 1, "desktop", transform: matrix);
        }

        double snow = mod("static");
        int frame = (int)((Math.Floor(beat * 16) % 4 + 4) % 4), i = 0;
        string staticSprite = d.Static ?? "sp_static";
        foreach (var pos in new[] { new Vector2(0, 0), new(160, 0), new(160, 90), new(0, 90) })
            AddBox(sprites, specs, ref order, staticSprite, pos.X, pos.Y, 160, 90, snow, (frame + i++) % 4, stage: "desktop");

        // obj_times_gimmick.Create schedules obj_disboard_notif on the first
        // 145 BPM segment. Its Draw GUI follows the entire desktop's GUI Begin.
        const string notice = "sp_disboard";
        if (beat is >= 283.75 and < 287.5 &&
            (specs.ContainsKey(notice) || definition.RequiredSprites.ContainsKey(notice)))
        {
            double age = (beat - 283.75) * 60 / 145;
            double x = 320 - 90 * Easings.Eval("outCubic", Math.Min(1, age / .5));
            AddSprite(sprites, ref order, notice, x, 110, .5, .5, stage: "desktop");
        }
    }
}
