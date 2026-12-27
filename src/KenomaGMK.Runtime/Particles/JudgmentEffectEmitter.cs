using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Notes;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Particles;

/// <summary>判定视觉特效引用的精灵类别。</summary>
public enum JudgmentSpriteKind : byte
{
    NoteParticle = 0,
    DiamondDust = 1
}

/// <summary>无堆分配的判定绘制命令接收端；宿主实现该值类型接收端即可直接提交到 GPU 批次或模板捕获缓冲。</summary>
public interface IJudgmentEffectSink
{
    void Fill(Rect bounds, Color color);
    void Sprite(JudgmentSpriteKind kind, int frame, bool legacy, Rect bounds, Color color, float angle);
}

/// <summary>6222 draws one shared square system followed by one shared diamond system, not one pair per hit.</summary>
public enum JudgmentPass { Combined, Indicators, Squares, Diamonds }

/// <summary>单条已求值的判定绘制命令（适用于离线测试或需要保留命令列表的宿主）。</summary>
public readonly record struct JudgmentDrawCommand(
    bool IsFill,
    JudgmentSpriteKind SpriteKind,
    int Frame,
    bool Legacy,
    Rect Bounds,
    Color Color,
    float Angle);

/// <summary>将判定特效收集到可复用列表的轻量接收端。</summary>
public readonly struct JudgmentCommandListSink(List<JudgmentDrawCommand> output) : IJudgmentEffectSink
{
    public void Fill(Rect bounds, Color color) =>
        output.Add(new(true, default, 0, false, bounds, color, 0));

    public void Sprite(JudgmentSpriteKind kind, int frame, bool legacy, Rect bounds, Color color, float angle) =>
        output.Add(new(false, kind, frame, legacy, bounds, color, angle));
}

/// <summary>
/// 统一判定表现与命中/连击粒子规则：对应原版 handle_judgement_normal / handle_judgement_wide、
/// obj_noteIndicatorNew / obj_noteIndicatorWideNew、o_pt_note、o_pt_diamonddust2 与 o_combodisplay 钻尘。
/// 所有位置、速度、透明度与帧号均按 age 闭式求值，保证预览、暂停、任意跳转、倒退与离线导出一致。
/// </summary>
public static class JudgmentEffectEmitter
{
    /// <summary>指示框存活 0.5 秒：透明度补间延迟 1/6 秒再走 1/3 秒，也是三种命中特效中最长的扫描窗口。</summary>
    public const double IndicatorLife = .5;
    // Offline CGMK uses a 60 Hz Step grid anchored at the requested frame.
    // A note born between Steps first draws at full opacity, not partway through its fade.
    public const double ParticleStep = 1d / 60;
    public static double CompletedStepAge(double age) =>
        age <= 0 ? age : Math.Floor(age / ParticleStep + 1e-8) * ParticleStep;

    static double SpriteOpacity(double alpha) => Math.Floor(Math.Clamp(alpha, 0, 1) * 255) / 255;

    /// <summary>At native scale match the runner's point-sampled dust sprite edges.
    /// Resolve half-texel ties after rounding the edge to the subpixel grid.</summary>
    public static float DustOrigin(float position, float pixelScale) =>
        pixelScale == 1f ? MathF.Ceiling(MathF.Round(position * 256f) / 256f - .5f) : position;
    public const double IndicatorGrow = 1.0 / 3;
    public const double IndicatorFadeDelay = 1.0 / 6;

    /// <summary>原版粒子每帧扣 delta_s * 240 / lifetime（Legacy 为 120）的透明度。</summary>
    public const double NoteParticleLife = 50;
    public const double DustLife = 75;
    public const double WideDustLife = 70;
    public const double DustAlpha = .8;
    public const double LegacyDustLife = 75;
    public const double LegacyDustAlpha = .6;

    /// <summary>每簇颗粒数（原版闭区间 for i = 0..arg4）。</summary>
    public const int NoteParticleCount = 7;
    public const int DustCount = 4;
    public const int LegacyDustCount = 2;
    public const int DustFrameCount = 4;

    /// <summary>o_combodisplay 每次判定从连击数两侧喷出的四簇钻尘参数。</summary>
    public const double ComboDustLife = 70;
    public const double ComboDustAlpha = .5;
    public const double ComboDustY = 16;
    public const int ComboDustCount = 2;
    public const double ComboDustWindow = ComboDustAlpha * ComboDustLife / 240;

    /// <summary>Legacy 模式下命中颗粒与钻尘使用的精灵资源名。</summary>
    public const string LegacyNoteParticleSprite = "sp_lg_noteparticle";
    public const string LegacyDiamondDustSprite = "sp_lg_diamonddust";

    /// <summary>
    /// 档位配色（RGB），下标即判定档位（0=A.CRITICAL, 1=CRITICAL, 2=GREAT, 3=GOOD, 4=FAILED）。
    /// A.CRITICAL 与 CRITICAL 共用黄色，之后依次是绿、青、红。
    /// </summary>
    public static readonly Color[] JudgementColors =
    [
        Color.Hex(0xFFFF00),
        Color.Hex(0xFFFF00),
        Color.Hex(0x00FF00),
        Color.Hex(0x00FFFF),
        Color.Hex(0xFF0000)
    ];

    static readonly Color LegacyGreatIndicatorColor = Color.Hex(0xFF00FF);

    /// <summary>返回指定档位的基础颜色；Legacy 指示框的 GREAT 档使用品红。</summary>
    public static Color TierColor(int tier, bool legacyIndicator = false) =>
        legacyIndicator && tier == 2 ? LegacyGreatIndicatorColor : JudgementColors[tier];

    /// <summary>原版 TARGET_Y_POS()：判定线被 driven 按当前 BPM 顶离 144。特效创建时求值一次。</summary>
    public static double JudgmentLineY(GimmickTimeline timeline, double time) =>
        JudgmentLineY(timeline.Get("driven", time), timeline.Bpm.BpmAtBeat(timeline.Bpm.Beat(time)),
            timeline.Get("scrollspeed", time), timeline.Get("velocity", time));

    internal static double JudgmentLineY(double driven, double bpm, double speed, double velocity) =>
        144 - driven * bpm / 60 * speed * velocity * 22;

    /// <summary>由判定时刻与轨道号导出的确定性随机种子。</summary>
    public static uint HitSeed(double hitTime, int lane) =>
        unchecked((uint)(long)Math.Round(hitTime * 1000) * 131u + (uint)lane * 17u);

    /// <summary>由判定时刻导出的连击钻尘确定性随机种子。</summary>
    public static uint ComboDustSeed(double hitTime) =>
        unchecked((uint)(long)Math.Round(hitTime * 1000) * 977u);

    /// <summary>判断某条判定事件在当前配置下是否需要产出命中特效。</summary>
    public static bool ShouldEmitHit(ScoreState.Hit hit, bool includeHoldTicks) =>
        hit.Kind != ScoreState.HitKind.Mine && (hit.Kind != ScoreState.HitKind.HoldTick || includeHoldTicks);

    /// <summary>
    /// 为单次判定发射完整的指示框、音符颗粒与钻尘命令。
    /// 顺序严格遵循原版创建次序（指示框 → 音符颗粒 → 钻尘），并在不分配临时堆对象的前提下写入 <paramref name="sink"/>。
    /// </summary>
    public static void EmitHit<TSink>(
        GimmickTimeline timeline,
        ScoreState.Hit hit,
        int tier,
        double time,
        double visualDelayMs,
        bool includeHoldTicks,
        bool legacy,
        bool particlesOnly,
        bool useLegacyTransitions,
        ref TSink sink,
        JudgmentPass pass = JudgmentPass.Combined)
        where TSink : struct, IJudgmentEffectSink
    {
        if (!ShouldEmitHit(hit, includeHoldTicks))
            return;

        double age = time - hit.Time;
        bool stepped = pass != JudgmentPass.Combined && !legacy;
        bool indicator = pass is JudgmentPass.Combined or JudgmentPass.Indicators;
        bool squares = pass is JudgmentPass.Combined or JudgmentPass.Squares;
        bool diamonds = pass is JudgmentPass.Combined or JudgmentPass.Diamonds;
        if (stepped)
        {
            age = CompletedStepAge(age);
            if ((pass == JudgmentPass.Squares && age * 240 >= NoteParticleLife) ||
                (pass == JudgmentPass.Diamonds && age * 240 >= DustAlpha * DustLife)) return;
        }
        bool wide = hit.Kind == ScoreState.HitKind.Wide;
        int lane = hit.Lane;
        int chartLane = wide ? lane - 4 : lane;
        float cx = (float)(NoteGeometry.LaneX(wide, chartLane) + timeline.NoteX(hit.Time, lane, hit.Lead + visualDelayMs));
        float cy = (float)JudgmentLineY(timeline, hit.Time);
        uint seed = HitSeed(hit.Time, lane);
        double indicatorAge = useLegacyTransitions && timeline.HasUiTransitions
            ? timeline.HitIndicatorAge(hit.Time, time)
            : age;
        bool isTick = hit.Kind == ScoreState.HitKind.HoldTick;
        EmitHit(
            cx,
            cy,
            age,
            indicatorAge,
            lane,
            tier,
            seed,
            showIndicator: indicator && !isTick,
            showBurstParticles: squares && !isTick,
            showSparks: diamonds,
            legacy: legacy,
            particlesOnly: particlesOnly,
            ref sink, particleStep: stepped ? ParticleStep : 0);
    }

    /// <summary>
    /// 按已求值的判定线位置与真实判定标志发射指示框、音符颗粒与钻尘命令（同时服务实时玩家判定事件与离线预览回放）。
    /// 支持根据宿主粒子密度设置传入缩放后的颗粒数。
    /// </summary>
    public static void EmitHit<TSink>(
        float cx,
        float cy,
        double age,
        double indicatorAge,
        int lane,
        int tier,
        uint seed,
        bool showIndicator,
        bool showBurstParticles,
        bool showSparks,
        bool legacy,
        bool particlesOnly,
        ref TSink sink,
        int noteParticleCount = NoteParticleCount,
        int dustCount = DustCount,
        int? legacyDustCount = null, double particleStep = 0)
        where TSink : struct, IJudgmentEffectSink
    {
        if (age < 0 && indicatorAge < 0)
            return;

        bool wide = lane >= 4;
        if (!particlesOnly && showIndicator)
            EmitIndicator(cx, cy, indicatorAge, wide, tier, legacy, ref sink);

        if (legacy && !particlesOnly)
            return;

        int effectiveDustCount = legacy ? (legacyDustCount ?? LegacyDustCount) : dustCount;
        // Both chip and wide hits share o_note_particlesystem.diamonds.
        double wideLife = particleStep > 0 ? DustLife : WideDustLife;

        if (showBurstParticles && noteParticleCount > 0)
        {
            if (wide)
            {
                for (int cluster = -1; cluster <= 1; cluster++)
                    EmitNoteParticles(cx + cluster * 22, cy, age, seed + (uint)(cluster + 1) * 64, tier, legacy, ref sink, noteParticleCount, particleStep);
            }
            else
            {
                EmitNoteParticles(cx - 11, cy, age, seed, tier, legacy, ref sink, noteParticleCount, particleStep);
                EmitNoteParticles(cx + 11, cy, age, seed + 64, tier, legacy, ref sink, noteParticleCount, particleStep);
            }
        }

        if (showSparks && effectiveDustCount > 0)
        {
            var tint = JudgementColors[tier];
            if (wide)
            {
                switch (lane)
                {
                    case 4:
                        EmitDust(cx, cy, age, seed + 8u * 64, -5f, -.4f, wideLife, tint, ref sink, effectiveDustCount, legacy: legacy, preserveScaledCount: true, particleStep: particleStep);
                        EmitDust(cx + 22, cy, age, seed + 9u * 64, -5f, .4f, wideLife, tint, ref sink, effectiveDustCount, legacy: legacy, preserveScaledCount: true, particleStep: particleStep);
                        break;
                    case 5:
                        EmitDust(cx, cy, age, seed + 8u * 64, -5f, -.4f, wideLife, tint, ref sink, effectiveDustCount, legacy: legacy, preserveScaledCount: true, particleStep: particleStep);
                        EmitDust(cx, cy, age, seed + 9u * 64, 5f, -.4f, wideLife, tint, ref sink, effectiveDustCount, legacy: legacy, preserveScaledCount: true, particleStep: particleStep);
                        break;
                    default:
                        EmitDust(cx, cy, age, seed + 8u * 64, 5f, -.4f, wideLife, tint, ref sink, effectiveDustCount, legacy: legacy, preserveScaledCount: true, particleStep: particleStep);
                        EmitDust(cx - 22, cy, age, seed + 9u * 64, 5f, .4f, wideLife, tint, ref sink, effectiveDustCount, legacy: legacy, preserveScaledCount: true, particleStep: particleStep);
                        break;
                }
            }
            else
            {
                EmitDust(cx - 11, cy, age, seed + 128, -.4f, -1.3f, DustLife, tint, ref sink, effectiveDustCount, legacy: legacy, preserveScaledCount: true, particleStep: particleStep);
                EmitDust(cx + 11, cy, age, seed + 192, .4f, -1.3f, DustLife, tint, ref sink, effectiveDustCount, legacy: legacy, preserveScaledCount: true, particleStep: particleStep);
            }
        }
    }

    /// <summary>发射单个连击钻尘命中（四簇，位于 160 ± offset、y = 16，不受 uialpha 控制）。</summary>
    public static void EmitComboDustHit<TSink>(
        GimmickTimeline timeline,
        double hitTime,
        double time,
        float offset,
        ref TSink sink)
        where TSink : struct, IJudgmentEffectSink =>
        EmitComboDust(time - hitTime, ComboDustSeed(hitTime), offset, timeline.Get("hide_combo", hitTime) != 0, ref sink);

    /// <summary>无时间轴耦合的连击钻尘发射重载（支持实时宿主粒子密度缩放）。</summary>
    public static void EmitComboDust<TSink>(
        double age,
        uint seed,
        float offset,
        bool hideCombo,
        ref TSink sink,
        int count = ComboDustCount)
        where TSink : struct, IJudgmentEffectSink
    {
        if (hideCombo || count <= 0 || age < 0)
            return;

        for (int burst = 0; burst < 4; burst++)
        {
            float vx = burst < 2 ? -1 : 1;
            float vy = (burst % 2 == 0 ? -1 : 1) * .4f;
            EmitDust(160 + vx * offset, (float)ComboDustY, age, seed + (uint)burst * 64, vx, vy,
                ComboDustLife, Color.White, ref sink, count, ComboDustAlpha);
        }
    }

    /// <summary>obj_noteIndicatorNew / obj_noteIndicatorWideNew：判定线上张开的 1px 空心矩形。</summary>
    public static void EmitIndicator<TSink>(
        float cx,
        float cy,
        double age,
        bool wide,
        int tier,
        bool legacy,
        ref TSink sink)
        where TSink : struct, IJudgmentEffectSink
    {
        if (age >= IndicatorLife)
            return;

        double grow = Easings.Eval("outExpo", age / IndicatorGrow);
        double alpha = age < IndicatorFadeDelay
            ? 1
            : 1 - Easings.Eval("outExpo", (age - IndicatorFadeDelay) / IndicatorGrow);
        float dx = (float)((wide ? (legacy ? 30 : 27) : 15) * grow);
        float dy = (float)(7 * grow);
        float x1 = MathF.Round(cx - dx);
        float x2 = MathF.Round(wide || legacy ? cx + dx : cx - 1 + dx);
        float y1 = MathF.Round(cy - dy);
        float y2 = MathF.Round(cy + dy);
        // draw_sprite_ext(sp_pixel) truncates its vertex opacity to an RGBA8 byte
        // before blending. Rounding the output instead changes overlapping notes.
        var color = TierColor(tier, legacyIndicator: legacy).Alpha(SpriteOpacity(alpha));

        sink.Fill(new(x1, y1, x2 - x1 + 1, 1), color);
        sink.Fill(new(x1, y2, x2 - x1 + 1, 1), color);
        if (y2 - y1 > 1)
        {
            sink.Fill(new(x1, y1 + 1, 1, y2 - y1 - 1), color);
            sink.Fill(new(x2, y1 + 1, 1, y2 - y1 - 1), color);
        }
    }

    /// <summary>o_pt_note：spawn_particles_area_variant 撒出的一簇 45° 小菱形，向四周匀速散开。</summary>
    public static void EmitNoteParticles<TSink>(
        float cx,
        float cy,
        double age,
        uint seed,
        int tier,
        bool legacy,
        ref TSink sink,
        int count = NoteParticleCount, double particleStep = 0)
        where TSink : struct, IJudgmentEffectSink
    {
        if (count <= 0)
            return;
        double frames = age * (legacy ? 120 : 240);
        double alpha = 1 - frames / NoteParticleLife;
        if (alpha <= 0)
            return;

        float half = (float)(4 * alpha);
        float travel = (float)frames;
        var color = Color.White.Alpha(particleStep > 0 ? SpriteOpacity(alpha) : alpha);
        for (int i = 0; i < count; i++)
        {
            float vx = (ParticleMotion.Hash(seed + (uint)i * 2) * 2 - 1) * .75f;
            float vy = (ParticleMotion.Hash(seed + (uint)i * 2 + 1) * 2 - 1) * .4f;
            float x = cx + vx * travel;
            float y = cy + vy * travel;
            sink.Sprite(JudgmentSpriteKind.NoteParticle, tier, legacy, new(x - half, y - half, half * 2, half * 2), color, 45f);
        }
    }

    /// <summary>o_pt_diamonddust2：spawn_particles_directional 撒出的一簇方向性钻尘。</summary>
    public static void EmitDust<TSink>(
        float cx,
        float cy,
        double age,
        uint seed,
        float xspd,
        float yspd,
        double life,
        Color tint,
        ref TSink sink,
        int count = DustCount,
        double start = DustAlpha,
        bool legacy = false,
        bool preserveScaledCount = false, double particleStep = 0)
        where TSink : struct, IJudgmentEffectSink
    {
        if (legacy)
        {
            start = LegacyDustAlpha;
            if (!preserveScaledCount) count = LegacyDustCount;
            life = LegacyDustLife;
            tint = Color.White;
        }
        if (count <= 0)
            return;

        double rate = legacy ? 120 : 240;
        double fade = rate / life;
        double alpha = start - age * fade;
        if (alpha <= 0)
            return;

        // Diamond velocity is scaled by the opacity BEFORE each Step's alpha decrement.
        float travel = (float)(rate * age * (start - fade * (age - particleStep) / 2));
        var color = tint.Alpha(particleStep > 0 ? SpriteOpacity(alpha) : alpha);
        for (int i = 0; i < count; i++)
        {
            float vx = ParticleMotion.Hash(seed + (uint)i * 2) * .5f * xspd;
            float vy = ParticleMotion.Hash(seed + (uint)i * 2 + 1) * .5f * yspd;
            int frame = (int)(ParticleMotion.Hash(seed + (uint)i * 2 + 128) * (legacy || particleStep > 0 ? DustFrameCount : 5)) % DustFrameCount;
            sink.Sprite(JudgmentSpriteKind.DiamondDust, frame, legacy,
                new(cx + vx * travel - 4, cy + vy * travel - 4, 9, 9), color, 0f);
        }
    }
}
