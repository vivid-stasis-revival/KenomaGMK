#nullable enable
using System;
using System.Collections.Generic;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Notes;
using KenomaGMK.Graphics.Scene;

internal static class RenderMigrationChecks
{
    sealed class FakeFeedbackHost : INativeFeedbackHost
    {
        public Func<long, double> Hom { get; init; } = static _ => .98;
        public Action? OnCancelCheck { get; init; }
        public Action<long>? OnRenderTick { get; init; }
        public bool HasHistoryTexture { get; set; }
        public int ClearCalls { get; private set; }
        public int BypassCalls { get; private set; }
        public int HomLookups { get; private set; }
        public List<long> RenderedTicks { get; } = [];
        public List<long> RestoredCheckpoints { get; } = [];
        public List<long> SavedCheckpoints { get; } = [];
        public List<long> EvictedCheckpoints { get; } = [];

        public double SampleHom(long tick) { HomLookups++; return Hom(tick); }
        public void ThrowIfCancellationRequested() => OnCancelCheck?.Invoke();
        public void ClearHistoryAndCheckpoints() { ClearCalls++; HasHistoryTexture = false; }
        public void RestoreCheckpoint(long tick) { RestoredCheckpoints.Add(tick); HasHistoryTexture = true; }
        public void RenderTick(long tick, double timeSeconds)
        {
            if (Math.Abs(timeSeconds - tick / 60.0) > 1e-12)
                throw new Exception($"Unexpected tick time {timeSeconds:R} for tick {tick}");
            RenderedTicks.Add(tick);
            OnRenderTick?.Invoke(tick);
            HasHistoryTexture = true;
        }
        public void RenderBypass(double timeSeconds) => BypassCalls++;
        public bool CanSaveCheckpoint => HasHistoryTexture;
        public void SaveCheckpoint(long tick) => SavedCheckpoints.Add(tick);
        public void EvictCheckpoint(long tick) => EvictedCheckpoints.Add(tick);
    }

    readonly struct FeedbackHostAdapter(FakeFeedbackHost target) : INativeFeedbackHost
    {
        public double SampleHom(long tick) => target.SampleHom(tick);
        public void ThrowIfCancellationRequested() => target.ThrowIfCancellationRequested();
        public void ClearHistoryAndCheckpoints() => target.ClearHistoryAndCheckpoints();
        public void RestoreCheckpoint(long tick) => target.RestoreCheckpoint(tick);
        public void RenderTick(long tick, double timeSeconds) => target.RenderTick(tick, timeSeconds);
        public void RenderBypass(double timeSeconds) => target.RenderBypass(timeSeconds);
        public bool CanSaveCheckpoint => target.CanSaveCheckpoint;
        public void SaveCheckpoint(long tick) => target.SaveCheckpoint(tick);
        public void EvictCheckpoint(long tick) => target.EvictCheckpoint(tick);
    }

    internal static void Run()
    {
        CheckNoteGeometryLaneX();
        CheckLaneBeamPrimitives();
        CheckPlayfieldBandsWithPlan();
        CheckNativeFeedbackController();
        Console.WriteLine("PASS RenderMigrationChecks: LaneX, LaneBeam, PlayfieldLayerBands(plan), and NativeFeedbackController");
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("RenderMigrationChecks: " + message);
    }

    static void CheckNoteGeometryLaneX()
    {
        Check(NoteGeometry.LaneX(0, 0) == 126f && NoteGeometry.LaneX(0, 3) == 195f, "Chip LaneX");
        Check(NoteGeometry.LaneX(1, 0) == 137f && NoteGeometry.LaneX(8, 2) == 183f, "Bumper LaneX");
        Check(NoteGeometry.LaneX(false, 2) == 172f && NoteGeometry.LaneX(true, 1) == 160f, "Bool LaneX");
    }

    static void CheckLaneBeamPrimitives()
    {
        Check(LaneBeam.CubicDecay(0) == 1f && LaneBeam.CubicDecay(0.5) == 0.125f && LaneBeam.CubicDecay(1) == 0f, "CubicDecay curve");
        var rise = LaneBeam.EvaluateScale(1.0, 2.0, 1.03125);
        Check(rise == (1f, .875f), "Beam half-rise");
        var hold = LaneBeam.EvaluateScale(1.0, 2.0, 1.5);
        Check(hold == (1f, 1f), "Beam full hold");
        var decay = LaneBeam.EvaluateScale(1.0, 2.0, 2.125);
        Check(decay == (.125f, 1f), "Beam half-release");

        byte[] ramp = new byte[LaneBeam.RampTextureHeight * 4];
        LaneBeam.WriteAlphaRampRgba(ramp);
        Check(ramp[0] == 255 && ramp[3] == 0 && ramp[4 + 3] == 0 && ramp[143 * 4 + 3] == 255, "LaneBeam 1x144 alpha ramp");

        Span<(float Width, float Height)> scales = stackalloc (float, float)[4];
        scales[0] = (1f, 1f);
        scales[1] = (.5f, .5f);
        scales[2] = (1f, 1f);
        scales[3] = (0f, 1f);
        Span<LaneBeamQuad> quads = stackalloc LaneBeamQuad[4];

        int modernCount = LaneBeam.EvaluateQuads(scales, opacity: .8, backgroundAlpha: 1.0, legacy: false, greenLeft: false, quads);
        Check(modernCount == 3, "Modern active beam count");
        Check(quads[0].Lane == 0 && quads[0].Bounds == new Rect(115, 0, 22, 144) && !quads[0].UseLegacySprite
            && MathF.Abs(quads[0].Color.A - 0.2f) < 1e-6f && quads[0].Color.B == 1f, "Modern left lane 0 geometry/color");
        Check(quads[2].Lane == 2 && quads[2].Color.R == 1f && quads[2].Color.G == 0f, "Modern right lane 2 pink");

        int greenCount = LaneBeam.EvaluateQuads(scales, opacity: 1.0, backgroundAlpha: 1.0, legacy: true, greenLeft: true, quads);
        Check(greenCount == 3 && !quads[0].UseLegacySprite && quads[0].Color.G == 1f && quads[0].Color.A == 1f, "Legacy + greenleft uses tinted ramp");

        int legacyCount = LaneBeam.EvaluateQuads(scales, opacity: .5, backgroundAlpha: .5, legacy: true, greenLeft: false, quads);
        Check(legacyCount == 3 && quads[0].UseLegacySprite && quads[0].LegacyFrame == 0 && quads[2].LegacyFrame == 1
            && quads[0].Color == Color.White.Alpha(0.25), "Legacy beam sprite/frame/alpha");

        Check(LaneBeam.EvaluateQuads(scales, opacity: 0, backgroundAlpha: 1, legacy: false, greenLeft: false, quads) == 0, "Zero opacity suppresses beams");
    }

    static void CheckPlayfieldBandsWithPlan()
    {
        var modernPlan = new PlayfieldLayerBands.PlayfieldOverlayPlan(
            true, false, PlayfieldLayerBands.DefaultRailsSprite, 1f, false,
            true, PlayfieldLayerBands.DefaultHoldOverlaySprite, 0, false, 1f)
        {
            DrawNotes = true,
            DrawPressedHolds = true,
            DrawModernLaneBeams = true,
            DrawLegacyLaneBeams = false,
            DrawLegacyHitParticles = false
        };
        var seq = new List<string>();
        PlayfieldLayerBands.Draw(in modernPlan, l => seq.Add(l.ToString()), (lo, hi) => seq.Add($"[{lo},{hi})"));
        Check(seq.Contains("PressedHolds") && seq.Contains("[-200,-150)") && seq.Contains("[-150,-100)"), "PressedHolds splits [-200,-100) at -150");
        Check(seq.Contains("LaneBeams") && seq.Contains("[350,360)") && seq.Contains("[360,375)"), "LaneBeams splits [350,375) at 360");
        Check(!seq.Contains("LegacyLaneBeams") && !seq.Contains("LegacyHitParticles"), "Modern plan omits legacy depth -1000 passes");

        var legacyPlan = modernPlan with
        {
            LegacyRails = true,
            DrawModernLaneBeams = false,
            DrawLegacyLaneBeams = true,
            DrawLegacyHitParticles = true
        };
        seq.Clear();
        PlayfieldLayerBands.Draw(in legacyPlan, l => seq.Add(l.ToString()), (lo, hi) => seq.Add($"[{lo},{hi})"));
        Check(!seq.Contains("LaneBeams") && seq.Contains("[350,375)"), "Legacy plan keeps [350,375) unsplit");
        Check(seq[^2] == "LegacyLaneBeams" && seq[^1] == "LegacyHitParticles", "Legacy depth -1000 passes follow [400,1000)");
    }

    static void CheckNativeFeedbackController()
    {
        // 1. Parity with all HomPreviewChecks cases
        static void CheckInteractive(string name, long target, long previous, bool valid, long expected, bool keep, int lookups, long zeroAt = -1)
        {
            int calls = 0;
            var plan = NativeFeedbackController.PlanInteractiveFeedback(target, previous, valid, tick => { calls++; return tick == zeroAt ? 0 : .98; });
            Check(plan == (expected, keep) && calls == lookups && target - plan.PreviousTick <= 4, "Interactive plan: " + name);
        }
        CheckInteractive("cold seek", 60000, -1, false, 59996, false, 4);
        CheckInteractive("forward scrub", 60000, 100, true, 59996, false, 4);
        CheckInteractive("backward scrub", 60000, 70000, true, 59996, false, 4);
        CheckInteractive("normal playback", 60000, 59999, true, 59999, true, 1);
        CheckInteractive("duplicate target", 60000, 60000, true, 60000, true, 0);
        CheckInteractive("initial tick", 0, -1, false, -1, false, 1);
        CheckInteractive("zero-HOM destination", 60000, 100, true, 59999, false, 1, 60000);
        CheckInteractive("zero-HOM in tail", 60000, 100, true, 59997, false, 3, 59998);

        // 2. Bypass for None/Field and invalid time
        var controller = new NativeFeedbackController();
        var fake = new FakeFeedbackHost();
        var adapter = new FeedbackHostAdapter(fake);
        var ownerA = new object();
        controller.Render(RenderPipeline.ProxyBoundary.Field, ownerA, 1.0, 1, false, ref adapter);
        controller.Render(RenderPipeline.ProxyBoundary.AfterRoom, ownerA, -0.1, 1, false, ref adapter);
        controller.Render(RenderPipeline.ProxyBoundary.AfterRoom, ownerA, double.NaN, 1, false, ref adapter);
        Check(fake.BypassCalls == 3 && fake.RenderedTicks.Count == 0 && !controller.HasHistory, "Bypass paths");

        // 3. Sequential playback, BeginProxySurface ClearBlack -> RestoreHistory, pause (same tick), and checkpoint save/restore/evict
        var actions = new List<FeedbackSurfaceAction>();
        var seqFake = new FakeFeedbackHost
        {
            Hom = tick => tick == 0 ? 0 : 0.8,
            OnRenderTick = _ => actions.Add(controller.BeginProxySurface())
        };
        var seqAdapter = new FeedbackHostAdapter(seqFake);
        controller.Render(RenderPipeline.ProxyBoundary.BeforeRoom, ownerA, 0.0, 10, false, ref seqAdapter);
        controller.Render(RenderPipeline.ProxyBoundary.BeforeRoom, ownerA, 1.0 / 60.0, 10, false, ref seqAdapter);
        controller.Render(RenderPipeline.ProxyBoundary.BeforeRoom, ownerA, 1.0 / 60.0, 10, false, ref seqAdapter); // paused / duplicate tick
        Check(seqFake.RenderedTicks.Count == 2 && actions[0] == FeedbackSurfaceAction.ClearBlack && actions[1] == FeedbackSurfaceAction.RestoreHistory,
            "Sequential clear->restore & pause early-out");

        // Advance past 25 checkpoints (ticks 0, 300, 600, ..., 7500) to verify cadence & 24-slot eviction
        controller.Render(RenderPipeline.ProxyBoundary.BeforeRoom, ownerA, 7500 / 60.0, 10, false, ref seqAdapter);
        Check(controller.CheckpointCount == 24 && seqFake.EvictedCheckpoints.Count >= 1 && seqFake.EvictedCheckpoints[0] == 0,
            "Checkpoint cadence & max-24 FIFO eviction");

        // Rewind to tick 7205 should restore checkpoint 7200 and replay 7201..7205
        int beforeRewind = seqFake.RenderedTicks.Count;
        controller.Render(RenderPipeline.ProxyBoundary.BeforeRoom, ownerA, 7205 / 60.0, 10, false, ref seqAdapter);
        Check(seqFake.RestoredCheckpoints.Count == 1 && seqFake.RestoredCheckpoints[0] == 7200
            && seqFake.RenderedTicks.Count - beforeRewind == 5 && seqFake.RenderedTicks[^1] == 7205,
            "Rewind restores nearest checkpoint and replays tail");

        // Owner/context change resets checkpoints and history
        var ownerB = new object();
        int beforeClear = seqFake.ClearCalls;
        controller.Render(RenderPipeline.ProxyBoundary.BeforeRoom, ownerB, 0.0, 10, false, ref seqAdapter);
        Check(seqFake.ClearCalls == beforeClear + 1 && controller.LastTick == 0, "Owner change triggers reset");

        // Interactive mode through Render<THost> exercises bounded replay & zero-HOM reset
        var interactiveFake = new FakeFeedbackHost { Hom = tick => tick == 59998 ? 0 : 0.9 };
        var interactiveAdapter = new FeedbackHostAdapter(interactiveFake);
        controller.Render(RenderPipeline.ProxyBoundary.BeforeRoom, ownerB, 60000 / 60.0, 10, interactiveMode: true, ref interactiveAdapter);
        Check(interactiveFake.RenderedTicks.Count == 3 && interactiveFake.RenderedTicks[0] == 59998
            && interactiveFake.RenderedTicks[^1] == 60000 && interactiveFake.SavedCheckpoints.Count == 0,
            "Interactive Render<THost> respects zero-HOM inside window and skips checkpoints");

        // 4. TryComputeProxyFeedback
        Check(!RenderPipeline.TryComputeProxyFeedback(0, 4, out _), "hom=0 disables feedback draw");
        Check(RenderPipeline.TryComputeProxyFeedback(0.5, 8, out var fb)
            && MathF.Abs(fb.Opacity - 0.48f) < 1e-6f
            && MathF.Abs(fb.AngleDegrees + 2f) < 1e-5f, "TryComputeProxyFeedback angle & opacity");
    }
}
