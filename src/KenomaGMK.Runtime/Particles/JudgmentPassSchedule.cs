namespace KenomaGMK.Runtime.Particles;

/// <summary>Shared 6222 ordering, and the adapter from recorded hits to the preview emitter.</summary>
public static class JudgmentPassSchedule
{
    static readonly JudgmentPass[] Single = [JudgmentPass.Combined];
    static readonly JudgmentPass[] Staged = [JudgmentPass.Indicators, JudgmentPass.Squares, JudgmentPass.Diamonds];
    public static ReadOnlySpan<JudgmentPass> Passes(bool legacy, bool particlesOnly, bool staged) =>
        staged && !legacy && !particlesOnly ? Staged : Single;
    public static int Index(JudgmentPass pass, int i, int count) =>
        pass == JudgmentPass.Indicators ? count - 1 - i : i;

    public static void EmitRecorded<T>(JudgmentPass pass, float x, float y, double birth, double age,
        int lane, int tier, int part, int type, bool triggered, int density, bool reduced, bool legacy,
        bool particlesOnly, ref T sink) where T : struct, IJudgmentEffectSink
    {
        if (age < 0 || age >= JudgmentEffectEmitter.IndicatorLife ||
            type is 5 or 6 && tier == 0 || part == 2 && tier == 4) return;
        bool particles = density > 0 && triggered && !(part == 2 && tier == 3);
        bool staged = pass != JudgmentPass.Combined;
        if (staged) age = JudgmentEffectEmitter.CompletedStepAge(age);
        JudgmentEffectEmitter.EmitHit(x, y, age, age, lane, tier, JudgmentEffectEmitter.HitSeed(birth, lane),
            (part != 1 || tier == 4) && pass is JudgmentPass.Combined or JudgmentPass.Indicators,
            particles && !reduced && part != 1 && pass is JudgmentPass.Combined or JudgmentPass.Squares,
            particles && pass is JudgmentPass.Combined or JudgmentPass.Diamonds,
            legacy, particlesOnly, ref sink,
            particles ? 1 + (JudgmentEffectEmitter.NoteParticleCount - 1) / density : 0,
            particles ? 1 + (JudgmentEffectEmitter.DustCount - 1) / density : 0,
            particles ? 1 + (JudgmentEffectEmitter.LegacyDustCount - 1) / density : 0,
            staged ? JudgmentEffectEmitter.ParticleStep : 0);
    }
}
