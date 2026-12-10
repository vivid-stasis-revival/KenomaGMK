using System.Globalization;
using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>
/// 原版特殊演出的 60 Hz 步进控制器状态机（Starcrashers 遮罩粒子、Stargazers 侧星、Plaudite 尘埃、
/// Multigrode 价格、Pictured 脉冲与 glitch 方块、Stopmotion 控制台命令列表与 Angelstar 棋盘生成代）。
/// 与宿主无关，并将所有绘制生成委托给 <see cref="NativeBehaviorEmitter"/>。
/// </summary>
public sealed class NativeSteppedBehaviors
{
    sealed class EffectParticle
    {
        public string Kind = "";
        public double Birth, X, Y, Speed, Vx, Vy, Angle, Direction, Age, Life = 4, Alpha = 1, Hue;
        public float? BirthSaturation;
        public int Frame, Side;
        public bool Intro, Automatic, Red, Front;
    }

    ObjectParticleStream objectEmitter = new();
    readonly List<DustParticle> objectBirths=[];
    int objectTick;
    readonly List<EffectParticle> particles = [];
    readonly List<(double Time, double X, double Y, bool Red)> centerRects = [];
    readonly List<(double Time, double X, double EndY, bool Burst)> fireworks = [];
    readonly List<(double Time, double X1, double X2)> maskSlashes = [];
    readonly List<double> picturePulses = [];
    readonly List<NativeBehaviorEmitter.PictureCubePose> pictureCubes = [];
    readonly HashSet<(string, int, double)> eventKeys = [];
    readonly Dictionary<string, double> controlWrites = [];
    readonly List<int> consoleCommands = [];
    readonly bool[] checkerPixels = new bool[40 * 22];
    readonly double[] fruitPrices = new double[4];

    uint sideRandom, maskRandom, particleSeed,laneStarOrdinal;
    int lastAmbientTick;
    double starTimer, sideTimer, checkerOffset;
    bool fireworkRight, pictureVisible, pictureDead, ambientDestroyed, coverDestroyed;
    int pictureFrame, consoleCommandIndex, angelCheckerGeneration;
    double? endBlipBirth;
    int? priceBodyIndex;
    double bananaPrice;
    double endingParticleTime = double.PositiveInfinity;

    public NativeCheckerFrame? CheckerFrame(GimmickDefinition? definition, GimmickSteppedEngine engine) =>
        definition?.HasBehavior("checker-tint") == true
            ? new("sp_angelstar_checker", angelCheckerGeneration, (float)engine.Value("angelstar_checker_alpha"),
                Color.HsvToBgr(engine.Value("curcolor") / 255.0), definition.CheckerMode ?? 0)
            : null;

    public void Reset(GimmickSteppedEngine engine)
    {
        objectEmitter=new(); objectBirths.Clear(); objectTick=0;
        particles.Clear();
        centerRects.Clear();
        fireworks.Clear();
        maskSlashes.Clear();
        picturePulses.Clear();
        pictureCubes.Clear();
        eventKeys.Clear();
        controlWrites.Clear();
        consoleCommands.Clear();
        sideRandom = 27171;
        maskRandom = 0x5A7C8E13;
        particleSeed = 9127;
        starTimer = sideTimer = checkerOffset = 0;
        laneStarOrdinal=0;lastAmbientTick=0;
        fireworkRight = pictureVisible = pictureDead = ambientDestroyed = coverDestroyed = false;
        pictureFrame = consoleCommandIndex = angelCheckerGeneration = 0;
        endBlipBirth = null;
        priceBodyIndex = null;
        endingParticleTime = double.PositiveInfinity;
        uint priceRandom = 0xAF2024;
        var (fruits, banana) = PriceDialogueState.GeneratePrices(ref priceRandom);
        Array.Copy(fruits, fruitPrices, 4);
        bananaPrice = banana;
        RefreshChecker(engine);
    }

    static double HashUnit(ref uint seed) => ParticleMotion.Hash(seed++);
    double MaskRandom() => ParticleMotion.Next(ref maskRandom);
    int MaskInt(int low, int high) => low + (int)(MaskRandom() * (high - low + 1));

    void RefreshChecker(GimmickSteppedEngine engine)
    {
        double chance = engine.Value("lasthours_checker_chance");
        for (int x = 0; x < 40; x++)
            for (int y = 0; y < 22; y++)
                checkerPixels[x + y * 40] = MaskRandom() * 100 >= chance;
    }

    void SpawnSideStar(GimmickSteppedEngine engine, double seconds, int side, bool automatic, List<string> warnings)
    {
        if (particles.Count >= 100000)
        {
            if (!warnings.Contains("particle-budget")) warnings.Add("particle-budget");
            return;
        }
        int Integer(int low, int high) => low + Math.Min(high - low, (int)(HashUnit(ref sideRandom) * (high - low + 1)));
        double x = Integer(0, 110) + 210 * side, y = automatic ? Integer(-100, 80) : Integer(-10, 90);
        int frame = Integer(0, 3);
        double low = engine.Value("starspd_low"), high = engine.Value("starspd_high");
        double speed = low + (high - low) * HashUnit(ref sideRandom);
        particles.Add(new()
        {
            Kind = "side-star",
            Birth = seconds,
            X = x,
            Y = y,
            Side = side,
            Automatic = automatic,
            Hue = ((x * .6 + 180 - 62 * (automatic ? 0 : side)) * .7) / 255,
            Speed = speed,
            Frame = frame
        });
    }

    void SpawnMaskStar(GimmickSteppedEngine engine, double seconds, double x, double y, bool intro = false)
    {
        double low = engine.Value("starspd_low", fallback: 3), high = engine.Value("starspd_high", fallback: 5);
        particles.Add(new()
        {
            Kind = "mask-star",
            Birth = seconds,
            X = x,
            Y = y,
            Intro = intro,
            Speed = low + (high - low) * MaskRandom()
        });
    }

    public void Step(GimmickDefinition? definition, GimmickSteppedEngine engine, double timeMs, double dt,
        double particleDivisor, List<string> warnings)
    {
        if (definition == null) return;
        double seconds = timeMs / 1000.0;
        if(definition.ParticleEmitter is {} emitter && dt>0)
        {
            int tick=(int)Math.Floor(seconds*60+1e-8);
            if(tick>objectTick)
            {
                objectBirths.RemoveAll(p=>p.Death<=seconds);
                int frames=definition.Sprites.GetValueOrDefault(emitter.Sprite)?.EffectiveFrameCount
                    ?? definition.RequiredSprites.GetValueOrDefault(emitter.Sprite)?.Frames ?? 0;
                while(objectTick<tick && !objectEmitter.Exhausted)
                {
                    double birth=++objectTick/60d;
                    objectEmitter.Tick(emitter,frames,birth,engine.Value(emitter.IntervalMod),
                        emitter.SaturationMod is {} mod ? engine.Value(mod) : 0,objectBirths,warnings.Add);
                }
                objectTick=tick;
            }
        }
        int Count(int count) => ParticleMotion.Count(count, particleDivisor);

        foreach (var e in engine.Events)
        {
            if (e.TimeMs > timeMs || !eventKeys.Add((e.Name, e.SourceOrder, e.TimeMs))) continue;
            double birth = e.TimeMs / 1000.0;
            switch (e.Name)
            {
                case "starspawn" when definition.HasBehavior("side-starfield"):
                    for (int i = 0; i < Math.Min(4096, Math.Round(Math.Max(0, e.Value))); i++)
                    {
                        SpawnSideStar(engine, birth, 0, false, warnings);
                        SpawnSideStar(engine, birth, 1, false, warnings);
                    }
                    break;
                case "sides" when definition.HasBehavior("side-starfield"):
                    foreach (var p in particles.Where(static p => p.Kind == "side-star"))
                    {
                        p.X = Math.Floor(HashUnit(ref sideRandom) * 111) + 210 * p.Side;
                        p.Y = Math.Floor(HashUnit(ref sideRandom) * 181);
                    }
                    break;
                case "sg_endblip": endBlipBirth = birth; break;
                case "sg_endblip_destroy": endBlipBirth = null; break;
                case "spawn_star_mask":
                    SpawnMaskStar(engine, birth, MaskInt(5, 105), MaskInt(5, 160), true);
                    SpawnMaskStar(engine, birth, MaskInt(215, 315), MaskInt(5, 160), true);
                    break;
                case "spawn_centerrect_red": centerRects.Add((birth, 160, 90, true)); break;
                case "spawn_centerrect_black": centerRects.Add((birth, 160, 90, false)); break;
                case "laser_spawn":
                    int side = MaskInt(0, 1) * 207;
                    maskSlashes.Add((birth, MaskRandom() * 110 + side, MaskRandom() * 110 + side));
                    break;
                case "chorus_firework":
                    fireworks.Add((birth, MaskInt(10, 104) + (fireworkRight ? 206 : 0), MaskInt(20, 90), false));
                    fireworkRight = !fireworkRight;
                    break;
                case "refreshdialogue": priceBodyIndex = (int)engine.Value("dialogue_id"); break;
                case "sm_killcommand": consoleCommands.Clear(); break;
                case "sm_pushcommand": consoleCommands.Add(consoleCommandIndex++); break;
                case "plaudite_ending_event": endingParticleTime = birth; break;
                case "plaudite_pburst":
                    for (int group = 0; group < Math.Min(50000, Math.Ceiling(Math.Max(0, e.Value))); group++)
                    {
                        for (int child=0;child<Count(1);child++)
                        {
                            var dust=LayeredParticlesState.BurstBirth(birth,e.VisualSeed,group,child,(float)engine.Value("pburstspeed",fallback:1),engine.Value("rainbow"));
                            particles.Add(new(){Kind="plaudite-dust",Birth=birth,X=dust.X,Y=dust.Y,Vy=dust.Vy,Life=dust.Life,
                                Hue=dust.Hue,Frame=dust.Frame,BirthSaturation=dust.Saturation});
                        }
                    }
                    break;
                case "chorus_satalli_alli_particles":
                case "chorus_satalli_sat_particles":
                    bool fromLeft = e.Name == "chorus_satalli_alli_particles";
                    for (int n = 0; n < Math.Clamp(Math.Round(e.Value, MidpointRounding.ToEven), 0, 2500); n++)
                    {
                        double y = ParticleMotion.DirectionalY(ref maskRandom);
                        for (int child = 0; child < Count(1); child++)
                        {
                            var dust = ParticleMotion.DirectionalChild(fromLeft, ref maskRandom);
                            particles.Add(new()
                            {
                                Kind = "inverse-dust",
                                Birth = birth,
                                X = dust.X,
                                Y = y,
                                Vx = dust.Velocity,
                                Frame = dust.Frame,
                                Life = double.PositiveInfinity
                            });
                        }
                    }
                    break;
            }
        }

        if (definition.HasBehavior("instruction-panel"))
        {
            if (engine.Value("cover1") > 0) coverDestroyed = true;
            if (engine.WasControlWritten("sg_endblip", timeMs) && engine.Value("sg_endblip") > 0) { endBlipBirth = seconds; engine.Set("sg_endblip", 0); }
            if (engine.WasControlWritten("sg_endblip_destroy", timeMs) && engine.Value("sg_endblip_destroy") > 0) { endBlipBirth = null; engine.Set("sg_endblip_destroy", 0); }
        }
        if (definition.HasBehavior("ambient-lifecycle") && engine.Value("uialpha") <= 0) ambientDestroyed = true;
        engine.Set("native_ambient_enabled", ambientDestroyed || definition.HasBehavior("jacket-particles") ? 0 : 1);

        if (definition.Behavior("multiply-jacket") is { } component)
        {
            string[]? variants = component.SpriteLists.GetValueOrDefault("variants");
            double choice = engine.Value(component.Mods.GetValueOrDefault("frame", ""));
            if (variants != null && choice >= 0 && choice < variants.Length && choice == Math.Truncate(choice))
                controlWrites["jacket-index"] = choice;
        }
        if (definition.HasBehavior("sprite-dialogue"))
        {
            double picture = engine.Value("2_bg_pics");
            if (engine.WasControlWritten("2_bg_pics", timeMs))
            {
                if (picture >= .5) { pictureFrame = Math.Min(26, (int)(HashUnit(ref particleSeed) * 27)); engine.Set("2_bg_pics", 0); }
                pictureVisible = picture >= 0;
            }
            if (engine.WasControlWritten("2_dialbox_pulsar", timeMs) && engine.Value("2_dialbox_pulsar") >= .5)
            { picturePulses.Add(seconds); engine.Set("2_dialbox_pulsar", 0); }
            double glitch = engine.Value("1_glitch");
            if (glitch > 1) { pictureDead = true; pictureCubes.Clear(); }
            if (!pictureDead && glitch > 0 && dt > 0)
            {
                for (int i = 0; i < 90 && pictureCubes.Count < 400000; i++)
                {
                    double x = HashUnit(ref particleSeed) * 320, y = HashUnit(ref particleSeed) * 180;
                    for (int p = 0; p < 4; p++)
                        pictureCubes.Add(new(x + p % 2, y + p / 2, Math.Min(2, (int)(HashUnit(ref particleSeed) * 3))));
                }
            }
            if (pictureCubes.Count >= 400000 && !warnings.Contains("pictured-cube-budget")) warnings.Add("pictured-cube-budget");
        }
        if (definition.HasBehavior("masked-starfield") && engine.WasControlWritten("lasthours_checker_set", timeMs) && engine.Value("lasthours_checker_set") > 0)
        { RefreshChecker(engine); engine.Set("lasthours_checker_set", 0); }
        if (definition.HasBehavior("checker-tint") && timeMs > 0 && engine.WasControlWritten("angelstar_checker_set", timeMs) && engine.Value("angelstar_checker_set") > 0)
        { angelCheckerGeneration++; engine.Set("angelstar_checker_set", 0); }

        checkerOffset -= dt * 60 * engine.Value("sg_bg_speed");
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            var p = particles[i];
            p.Age = seconds - p.Birth;
            if (p.Age < 0) continue;
            switch (p.Kind)
            {
                case "side-star":
                    p.Y += p.Speed * engine.Value("star_pause") * dt * 60;
                    p.Angle += p.Speed * engine.Value("star_pause") * dt * 240;
                    p.Alpha = NativeBehaviorEmitter.Clamp01(Math.Min(2 * p.Age, 2 - p.Age / 2));
                    break;
                case "mask-star":
                    if (!p.Intro)
                    {
                        p.Y += p.Speed * engine.Value("starspd_multiplier", fallback: 1) * dt * 60;
                        p.Angle += p.Speed * engine.Value("starspd_multiplier", fallback: 1) * dt * 240;
                    }
                    p.Alpha = Math.Max(0, p.Intro ? 2 - p.Age / 2 : Math.Min(1, 2 - p.Age / 2));
                    break;
                case "lane-star":
                    p.Y += p.Speed * engine.Value("starspd_multiplier", fallback: 1) * dt * 60;
                    p.Angle += p.Speed * engine.Value("starspd_multiplier", fallback: 1) * dt * 240;
                    p.Alpha = Math.Max(0, Math.Min(1, 2 - p.Age / 2));
                    break;
                case "plaudite-dust":
                    p.X += (p.Vx + engine.Value("particlexpower")) * dt * 60;
                    p.Y += (p.Vy + engine.Value("particleypower")) * dt * 60;
                    p.Alpha = 1 - p.Age / p.Life;
                    if (engine.Value("plaudite_red_particle") >= .5) { p.Red = true; p.Front = engine.Value("plaudite_sect7bg") > .5; }
                    break;
                case "inverse-dust":
                    p.X += (p.Vx + engine.Value("particlexpower")) * dt * 60;
                    p.Y += engine.Value("particleypower") * dt * 60;
                    break;
            }
            if (p.Age >= p.Life || p.Kind == "inverse-dust" && ParticleMotion.InInverseMask(p.X)
                || p.Y >= 185 && p.Kind.Contains("star") || p.Kind == "plaudite-dust" && ParticleMotion.OutsideField(p.X, p.Y))
                particles.RemoveAt(i);
        }

        if (dt > 0 && seconds >= 0)
        {
            if (definition.HasBehavior("side-starfield") && engine.Value("star_pause") >= .5 && engine.Value("sg_starspawner") > 0)
            {
                sideTimer -= dt * 60;
                int guard = 0;
                while (sideTimer <= 0 && guard++ < 100)
                {
                    SpawnSideStar(engine, seconds, (int)(HashUnit(ref sideRandom) * 2), true, warnings);
                    sideTimer += Math.Max(.4, engine.Value("sg_starspawner"));
                }
            }
            if ((definition.HasBehavior("masked-starfield") || definition.HasBehavior("lane-starfield")) && engine.Value("starspawner_timer") > 0)
            {
                starTimer -= dt * 60;
                int guard = 0;
                while (starTimer <= 0 && guard++ < 100)
                {
                    if (definition.HasBehavior("masked-starfield"))
                    {
                        int side=MaskInt(0,1);
                        SpawnMaskStar(engine,seconds,MaskInt(0,110)+210*side,-5);
                    }
                    else
                    {
                        var pose=CustomStarTimeline.BirthPose(++laneStarOrdinal,engine.Value("starspd_low"),engine.Value("starspd_high"));
                        particles.Add(new(){Kind="lane-star",Birth=seconds,X=pose.X,Y=engine.Value("starspd_multiplier")<0?185:-5,
                            Frame=pose.Frame,Speed=pose.Velocity});
                    }
                    starTimer += Math.Max(.4, engine.Value("starspawner_timer"));
                }
            }
            if (definition.HasBehavior("jacket-particles") && seconds < endingParticleTime)
            {
                int tickNow=(int)Math.Floor(seconds*60+1e-8);
                int first=Math.Max(2,Math.Max(lastAmbientTick+1,tickNow-119));
                for(int tick=first+(first&1);tick<=tickNow;tick+=2)
                    for(int child=0;child<Count(1);child++)
                    {
                        var dust=AmbientDust.Birth(tick,child,engine.Value("rainbow"));
                        double age=Math.Max(0,seconds-dust.Time);
                        particles.Add(new(){Kind="plaudite-dust",Birth=dust.Time,X=dust.X+dust.Vx*age*60,Y=dust.Y+dust.Vy*age*60,
                            Vx=dust.Vx,Vy=dust.Vy,Life=dust.Life,Frame=dust.Frame,Hue=dust.Hue,BirthSaturation=dust.Saturation});
                    }
                lastAmbientTick=tickNow;
            }
        }

        for (int i = 0; i < fireworks.Count; i++)
        {
            var fw = fireworks[i];
            if (fw.Burst || seconds < fw.Time + 21d / 60) continue;
            for (int n = 0; n < 30; n++)
                particles.Add(new() { Kind = "fragment", Birth = fw.Time + 21d / 60, X = fw.X, Y = fw.EndY, Direction = MaskRandom() * Math.Tau, Speed = 2.8 + MaskRandom() * 2, Frame = MaskInt(0, 3), Life = 30 });
            fireworks[i] = fw with { Burst = true };
        }
        centerRects.RemoveAll(r => seconds - r.Time >= 1);
        maskSlashes.RemoveAll(s => seconds - s.Time >= 1);
        fireworks.RemoveAll(f => seconds - f.Time >= 1);
        picturePulses.RemoveAll(t => seconds - t >= 1d / 3);
    }

    public void AppendCommands(
        GimmickDefinition? definition,
        GimmickSteppedEngine engine,
        double timeMs,
        double beat,
        double offsetAndVisualMs,
        double noteAlignment,
        string inputDevice,
        IReadOnlyList<string> inputLabels,
        IReadOnlyList<int> inputIcons,
        float nativeFontLineHeight,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        List<NativeLineCommand> lines,
        List<NativeTextCommand> texts,
        List<NativeSurfaceCommand> surfaces)
    {
        if (definition == null) return;
        int order = 10000;
        double seconds = timeMs / 1000.0;
        double M(string name) => engine.Value(name);

        if(definition.ParticleEmitter is {} emitter)
            NativeBehaviorEmitter.EmitObjectParticles(emitter,objectBirths,seconds,sprites,ref order);
        foreach (var behavior in definition.Behaviors)
        {
            switch (behavior.Type)
            {
                case "reset-animation":
                    NativeBehaviorEmitter.ApplyResetAnimation(behavior, seconds,
                        engine.TimeAtBeat(behavior.Number("resetBeat", 0)).Time / 1000.0, sprites);
                    break;
                case "lyric-sprite":
                    NativeBehaviorEmitter.EmitLyricSprite(
                        PersistentSpriteTextState.SampleEvents(engine.Events, seconds), sprites, ref order);
                    break;
                case "target-track":
                    NativeBehaviorEmitter.EmitTargetTrack(definition, M, sprites, texts, ref order);
                    break;
                case "price-dialogue":
                    var (fallingY, fallingAlpha) = PriceDialogueState.FallingPricePose(
                        behavior.Number("fallingTimeMs", 239046), timeMs, offsetAndVisualMs, beat,
                        noteAlignment, engine.CurrentSourceBpm(timeMs), M);
                    NativeBehaviorEmitter.EmitPriceDialogue(definition, M, fruitPrices, bananaPrice,
                        priceBodyIndex, fallingY, fallingAlpha, sprites, texts, ref order);
                    break;
                case "side-starfield":
                    double checkerH = definition.Sprites.TryGetValue("sp_stargazers_checkers", out var cs) && cs.Height > 0 ? cs.Height : 180;
                    var sideStars = particles.Where(static p => p.Kind == "side-star")
                        .Select(static p => new SideStarFieldState.Pose(p.X, p.Y, p.Angle, p.Alpha, p.Hue, p.Frame, p.Automatic));
                    NativeBehaviorEmitter.EmitSideStarField(definition, M("sg_bg_alpha"), checkerOffset, checkerH,
                        sideStars, engine.Proxies.Count > 0, endBlipBirth, seconds, sprites, rects, ref order);
                    break;
                case "lane-starfield":
                    foreach (var p in particles)
                        if (p.Kind == "lane-star")
                            NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_sk_star", p.X, p.Y,
                                alpha: p.Alpha, frame: p.Frame, stage: GimmickStages.Background);
                    break;
                case "instruction-panel":
                    NativeBehaviorEmitter.EmitInstructionPanel(endBlipBirth, seconds, inputDevice, inputLabels, inputIcons,
                        coverDestroyed, sprites, rects, texts, ref order);
                    break;
                case "sprite-dialogue":
                    NativeBehaviorEmitter.EmitSpriteDialogue(definition, M, pictureVisible, pictureFrame,
                        picturePulses.Select(p => seconds - p), pictureCubes, sprites, ref order);
                    break;
                case "crt-console":
                    NativeBehaviorEmitter.EmitOperationConsole(definition, behavior, M, consoleCommands,
                        engine.Events, timeMs, definition.Console != null && definition.ReplaceJudgmentOverlay != true,
                        sprites, texts, ref order);
                    break;
                case "masked-starfield":
                    NativeBehaviorEmitter.EmitMaskedStarField(
                        definition, M, checkerPixels,
                        centerRects.Select(r => new NativeBehaviorEmitter.CenterRectPose(seconds - r.Time, r.Red)),
                        particles.Where(static p => p.Kind == "mask-star")
                            .Select(static p => new NativeBehaviorEmitter.MaskStarPose(p.X, p.Y, p.Angle, p.Alpha, p.Intro, p.Age)),
                        maskSlashes.Select(s => new NativeBehaviorEmitter.MaskSlashPose(s.X1, s.X2, seconds - s.Time)),
                        fireworks.Select(f => new NativeBehaviorEmitter.FireworkRocketPose(f.X, f.EndY, seconds - f.Time)),
                        particles.Where(static p => p.Kind == "fragment")
                            .Select(static p => new NativeBehaviorEmitter.FireworkFragmentPose(p.X, p.Y, p.Direction, p.Speed, p.Age, p.Frame)),
                        particles.Where(static p => p.Kind == "inverse-dust")
                            .Select(static p => new NativeBehaviorEmitter.InverseDustPose(p.X, p.Y, p.Frame)),
                        sprites, rects, lines, ref order);
                    break;
                case "grid-sides":
                    NativeBehaviorEmitter.EmitGridSides(definition, behavior, M, engine.Events, timeMs,
                        useLineAlphaMod: true, sprites, rects, ref order);
                    break;
                case "duration-slash":
                case "palette-slash":
                    NativeBehaviorEmitter.EmitNativeSlashes(behavior.Type, engine.Events, timeMs, lines, ref order);
                    break;
                case "desktop":
                    engine.Set("native_jacket_enabled", 0);
                    engine.Set("native_desktop", 1);
                    NativeBehaviorEmitter.EmitDesktop(definition, beat, engine.Difficulty, nativeFontLineHeight, M,
                        DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture), sprites, rects, texts, surfaces, ref order);
                    break;
                case "multiply-jacket":
                    engine.Set("native_jacket_enabled", 0);
                    NativeBehaviorEmitter.EmitMultiplyJacket(definition, behavior,
                        (int)controlWrites.GetValueOrDefault("jacket-index"), M, sprites, ref order);
                    break;
                case "jacket-particles":
                    var dust = particles.Where(static p => p.Kind == "plaudite-dust")
                        .Select(static p => new NativeBehaviorEmitter.PlauditeDustPose(p.X, p.Y, p.Alpha, p.Frame, p.Hue, p.Red, p.Front,p.BirthSaturation));
                    double transition = behavior.Number("transitionTime", 783.453);
                    NativeBehaviorEmitter.EmitJacketParticles(behavior, dust, engine.Events, timeMs,
                        endingParticleTime, transition, M, sprites, rects, lines, ref order);
                    break;
                case "room-fx":
                    NativeBehaviorEmitter.AddRect(rects, ref order, 0, 0, 320, 180, 0xFFFFFF, M("en_whiteoverlay"));
                    break;
                case "checker-tint":
                    engine.Set("native_checker_tint", Color.HsvToBgr(M("curcolor") / 255.0));
                    break;
                case "ambient-lifecycle":
                    break;
            }
        }
    }
}
