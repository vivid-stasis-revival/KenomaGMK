#nullable enable
using System;
using System.Runtime.InteropServices;
using KenomaGMK.SDL3;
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
        public double BypassTime { get; private set; }
        public void RenderBypass(double timeSeconds) { BypassTime = timeSeconds; BypassCalls++; }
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

    static void CheckSpriteStreams()
    {
        var legacy = new List<float>();
        var typed = new List<RenderPipeline.ProxyVertex>();
        var corners = SpriteStream.Corners(new Rect(-6, 4, 150, 40), 15);
        var uv = new Rect(.25f, .1f, -.125f, .5f);
        SpriteStream.Append(legacy, corners, uv, new(1, .25f, .5f, .5f), new(0, 1, 0, 1), .5f);
        SpriteStream.Append(typed, corners, uv, new(1, .25f, .5f, .25f), new(0, 1, 0, .5f), false);
        Check(legacy.Count == 48 && typed.Count == 6 && MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(legacy))
            .SequenceEqual(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(typed))), "Shared sprite stream ABI");
        Check(typed[1] == typed[4] && typed[2] == typed[3] && typed[5].TexCoord.X == .125f,
            "Sprite triangle order and mirrored UV");
        typed.Clear();
        SpriteStream.Append(typed, corners, uv, new(1, .25f, .5f, .25f), new(0, 1, 0, .5f), true);
        Check(typed[0].Color.X == .25f && typed[0].Color.W == .25f && typed[5].Color.Y == .5f,
            "Premultiplied RGB preserves alpha");
        var draw74 = RenderPipeline.PlanApplicationProxy(true, RenderPipeline.ProxyBoundary.Draw74);
        Check(draw74.MatchAlpha && draw74.ResolveOverBlack(false) && !draw74.ResolveOverBlack(true),
            "Draw74 resolves over black only without object shader");
        Check(!RenderPipeline.PlanApplicationProxy(false, RenderPipeline.ProxyBoundary.AfterRoom).MatchAlpha,
            "Native after-room proxy does not inherit Draw74 alpha");
        Console.WriteLine("PASS SpriteStream ABI, UV, tint and Draw74");
    }

    internal static void Run()
    {
        CheckSpriteStreams();
        CheckNoteGeometryLaneX();
        CheckLaneBeamPrimitives();
        CheckPlayfieldBandsWithPlan();
        CheckNativeFeedbackController();
        CheckGlowHistory();
        CheckLegacy200HudLayout();
        CheckWidePlayfieldProxyAndMultiRateFeedback();
        Console.WriteLine("PASS RenderMigrationChecks: LaneX, LaneBeam, PlayfieldLayerBands(plan), NativeFeedbackController, Legacy200HudLayout & WidePlayfield/MultiRateFeedback");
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

        // UI transition continuity
        ReadOnlySpan<double> edges = [2.125];
        var transitioned = LaneBeam.EvaluateScale(1.0, 2.0, 2.25, edges);
        Check(MathF.Abs(transitioned.Width - 0.125f * 0.125f) < 1e-6f && transitioned.Height == 1f, "LaneBeam transition continuity");

        // Item 3: Reverse-seek, non-finite guards, active held (+Infinity), and NaN quad culling
        ReadOnlySpan<double> emptyEdges = ReadOnlySpan<double>.Empty;
        Check(LaneBeam.EvaluateScale(double.NegativeInfinity, double.NegativeInfinity, 1.0) == (0f, 0f)
            && LaneBeam.EvaluateScale(double.NegativeInfinity, double.PositiveInfinity, 1.0) == (0f, 0f)
            && LaneBeam.EvaluateScale(2.0, 3.0, 1.5) == (0f, 0f)
            && LaneBeam.EvaluateScale(2.0, double.PositiveInfinity, 1.5) == (0f, 0f)
            && LaneBeam.EvaluateScale(1.0, double.NaN, 1.5) == (0f, 0f)
            && LaneBeam.EvaluateScale(double.NaN, 2.0, 1.5) == (0f, 0f)
            && LaneBeam.EvaluateScale(1.0, 2.0, double.NaN) == (0f, 0f)
            && LaneBeam.EvaluateScale(1.0, 2.0, double.PositiveInfinity) == (0f, 0f)
            && LaneBeam.EvaluateScale(1.0, double.PositiveInfinity, 1.5) == (1f, 1f),
            "3-arg LaneBeam.EvaluateScale non-finite, reverse-seek and active hold (+Infinity)");
        Check(LaneBeam.EvaluateScale(double.NegativeInfinity, double.PositiveInfinity, 1.0, edges) == (0f, 0f)
            && LaneBeam.EvaluateScale(2.0, double.PositiveInfinity, 1.5, edges) == (0f, 0f)
            && LaneBeam.EvaluateScale(1.0, double.NaN, 1.5, edges) == (0f, 0f)
            && LaneBeam.EvaluateScale(1.0, double.PositiveInfinity, 2.5, edges) == (1f, 1f)
            && LaneBeam.EvaluateScale(1.0, double.PositiveInfinity, 1.5, emptyEdges) == (1f, 1f),
            "4-arg LaneBeam.EvaluateScale non-finite, reverse-seek and active hold (+Infinity)");

        Span<(float Width, float Height)> nanScales = stackalloc (float, float)[4];
        nanScales[0] = (float.NaN, 1f);
        nanScales[1] = (1f, float.NaN);
        nanScales[2] = (-0.1f, 1f);
        nanScales[3] = (0f, 0f);
        Check(LaneBeam.EvaluateQuads(nanScales, 1.0, 1.0, legacy: false, greenLeft: false, quads) == 0,
            "LaneBeam.EvaluateQuads culls NaN and non-positive scales");

        // NativeSkinFrame stargazers HideTimingBumpers & legacy200
        var hiddenStargazers = new NativeSkinFrame("stargazers", HideTimingBumpers: true);
        var shownStargazers = new NativeSkinFrame("stargazers", HideTimingBumpers: false);
        var legacySkin = new NativeSkinFrame("legacy200", HideTimingBumpers: false);
        Check(hiddenStargazers.TimingBumper == "sp_empty" && shownStargazers.TimingBumper == "sp_note_bumper_timing_stargazers",
            "Stargazers TimingBumper respects HideTimingBumpers");
        Check(legacySkin.IsLegacy200 && legacySkin.Chip == "sp_lg_chip" && legacySkin.Bumper == "sp_lg_bumper"
            && legacySkin.TimingBumper == "sp_lg_bumper_timing", "Legacy200 NativeSkinFrame mapping");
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

    struct GlowProbe : IGlowHistoryHost
    {
        public int Resets;
        public bool Cancel;
        public readonly List<double> Frames;
        public GlowProbe() { Frames = []; }
        public void ThrowIfCancellationRequested() { if (Cancel) throw new OperationCanceledException(); }
        public void ResetGlow() => Resets++;
        public double PresentationAt(double local, double room) => local >= 0 ? local + 10 : room;
        public double SampleAlpha(double time) => time <= 1 ? 1 : .5;
        public void RenderPrior(double presentation, double room) => Frames.Add(presentation);
    }

    static void CheckGlowHistory()
    {
        var controller = new NativeFeedbackController();
        var host = new GlowProbe();
        var owner = new object();
        controller.ReplayGlow(owner, 1, true, 11, 63d/60, 2d/60, ref host);
        Check(System.Linq.Enumerable.SequenceEqual(host.Frames, new[] { 1d, 10d, 10d+1d/60 }), "Glow reset and route pre-roll");
        host.Frames.Clear();
        controller.ReplayGlow(owner, 1, true, 11, 63d/60, 2d/60, ref host);
        Check(host.Frames.Count == 0 && host.Resets == 1, "Glow paused duplicate");
        controller.ReplayGlow(owner, 1, true, 11, 65d/60, 4d/60, ref host);
        Check(host.Frames.Count == 1 && host.Frames[0] == 10d+3d/60, "Glow one missing tick at 30fps");
        controller.ReplayGlow(owner, 1, true, .5, .5, 0, ref host);
        Check(host.Resets == 2 && host.Frames.Count == 1, "Glow rewind to opaque frame");
        host.Cancel = true;
        try { controller.ReplayGlow(owner, 1, true, 2, 2, 0, ref host); throw new Exception("Missed cancellation"); }
        catch (OperationCanceledException) { }
        host.Cancel = false;
        controller.ReplayGlow(owner, 1, true, .5, .5, 0, ref host);
        Check(host.Resets == 3, "Glow cancellation invalidates history");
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
        foreach (double seconds in new[] {160.60,160.61})
        {
            controller.Render(RenderPipeline.ProxyBoundary.BeforeRoom, ownerA, seconds, 1, true, ref adapter, feedbackEnabled:false);
            Check(fake.BypassTime == seconds && !controller.HasHistory, "Zero-HOM proxy must not quantize or cache subframes");
        }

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

        // 5. Real-time step planner: 60Hz tick quantization, pause freeze, >60 FPS sub-frame overlay, <1/60s jitter tolerance, seek/zero-HOM reset
        var rt = new NativeFeedbackController();
        var s1 = new object();
        Check(rt.PlanRealtimeStep(RenderPipeline.ProxyBoundary.Field, s1, 0, 1.0, 0.8, paused: false) == RealtimeFeedbackAction.Bypass, "Realtime field bypass");
        Check(rt.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, s1, 0, 1.0, 0.8, paused: false) == RealtimeFeedbackAction.AdvanceFromBlack, "Realtime cold tick 60");
        Check(rt.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, s1, 0, 1.0 + 1.0 / 60.0, 0.8, paused: false) == RealtimeFeedbackAction.AdvanceFromHistory, "Realtime tick 61 restores history");
        Check(rt.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, s1, 0, 1.0 + 1.0 / 60.0 + 0.004, 0.8, paused: false) == RealtimeFeedbackAction.OverlayPreviousHistory, "Realtime 120/240 FPS sub-frame overlays previous history without advancing");
        Check(rt.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, s1, 0, 1.0 + 1.0 / 60.0 + 0.004, 0.8, paused: true) == RealtimeFeedbackAction.ReuseCommitted, "Realtime pause freezes HOM");
        Check(rt.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, s1, 0, 1.0 + 1.0 / 60.0 - 0.005, 0.8, paused: false) == RealtimeFeedbackAction.OverlayPreviousHistory, "Realtime <16.6ms audio jitter does not flash black");
        Check(rt.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, s1, 1, 2.0, 0.8, paused: false) == RealtimeFeedbackAction.AdvanceFromBlack, "Realtime forward SongSeekGeneration resets history");
        Check(rt.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, s1, 1, 2.0 + 1.0 / 60.0, 0.0, paused: false) == RealtimeFeedbackAction.AdvanceFromBlack, "Realtime hom=0 clears history");
    }

    static void CheckLegacy200HudLayout()
    {
        Check(Legacy200HudLayout.ScoreBounds.Count == 95 && Legacy200HudLayout.ComboBounds.Count == 95,
            "95-entry ScoreBounds & ComboBounds");

        int diffs = 0;
        for (int i = 0; i < 95; i++)
        {
            if (Legacy200HudLayout.ScoreBounds[i] != Legacy200HudLayout.ComboBounds[i])
                diffs++;
        }
        Legacy200GlyphBounds sbDash = default;
        Check(diffs == 5
            && Legacy200HudLayout.TryGetGlyphBounds(Legacy200HudLayout.AccScoreFontSprite, '%', out int pctIdx, out var sbPct)
            && pctIdx == 5 && sbPct == new Legacy200GlyphBounds(13, 13, 4, 5)
            && Legacy200HudLayout.TryGetGlyphBounds(Legacy200HudLayout.ComboFontSprite, '%', out _, out var cbPct)
            && cbPct == new Legacy200GlyphBounds(11, 10, 12, 11)
            && Legacy200HudLayout.TryGetGlyphBounds(Legacy200HudLayout.AccScoreFontSprite, '-', out _, out sbDash)
            && sbDash.Width == 0
            && Legacy200HudLayout.TryGetGlyphBounds(Legacy200HudLayout.ComboFontSprite, '-', out _, out var cbDash)
            && cbDash == new Legacy200GlyphBounds(13, 13, 7, 5)
            && Legacy200HudLayout.TryGetGlyphBounds(Legacy200HudLayout.ComboFontSprite, 'A', out _, out var cbA)
            && cbA == new Legacy200GlyphBounds(12, 10, 9, 11)
            && Legacy200HudLayout.TryGetGlyphBounds(Legacy200HudLayout.ComboFontSprite, 'M', out _, out var cbM)
            && cbM == new Legacy200GlyphBounds(12, 10, 9, 11)
            && Legacy200HudLayout.TryGetGlyphBounds(Legacy200HudLayout.ComboFontSprite, 'X', out _, out var cbX)
            && cbX == new Legacy200GlyphBounds(12, 10, 9, 11),
            "5 differing glyphs (%, -, A, M, X) preserved verbatim");

        // TryMapTrimmedGlyph: untrimmed vs exact TPAG trim vs tighter TPAG trim (no double-cropping)
        var zeroBox = new Legacy200GlyphBounds(12, 10, 9, 11);
        Check(Legacy200HudLayout.TryMapTrimmedGlyph(zeroBox, 0, 0, 32, 32, out var untrimmed)
            && untrimmed is { SourceX: 12, SourceY: 10, SourceWidth: 9, SourceHeight: 11, OffsetX: 0, OffsetY: 0 }
            && untrimmed.DestinationRect(200f, -3f, zeroBox.Y) == new Rect(200f, 6f, 9f, 11f),
            "Untrimmed 32x32 glyph mapping");
        Check(Legacy200HudLayout.TryMapTrimmedGlyph(zeroBox, 12, 10, 9, 11, out var exactTrim)
            && exactTrim is { SourceX: 0, SourceY: 0, SourceWidth: 9, SourceHeight: 11, OffsetX: 0, OffsetY: 0 }
            && exactTrim.NormalizedUv == new Rect(0f, 0f, 1f, 1f)
            && exactTrim.DestinationRect(200f, -3f, zeroBox.Y) == new Rect(200f, 6f, 9f, 11f),
            "Exact TPAG-trimmed 9x11 glyph avoids double-cropping");
        Check(Legacy200HudLayout.TryMapTrimmedGlyph(zeroBox, 13, 12, 7, 8, out var subTrim)
            && subTrim is { SourceX: 0, SourceY: 0, SourceWidth: 7, SourceHeight: 8, OffsetX: 1, OffsetY: 2 }
            && subTrim.NormalizedUv == new Rect(0f, 0f, 1f, 1f)
            && subTrim.DestinationRect(200f, -3f, zeroBox.Y) == new Rect(201f, 8f, 7f, 8f),
            "Tighter TPAG sub-trim preserves exact virtual ink screen coordinates");
        Check(!Legacy200HudLayout.TryMapTrimmedGlyph(sbDash, 0, 0, 1, 1, out _), "Zero-width virtual glyph returns false");

        // Centered sprite text layout & fallback tints
        Span<Legacy200GlyphPlacement> placements = stackalloc Legacy200GlyphPlacement[16];
        int laidOut = Legacy200HudLayout.LayoutCenteredSpriteText(Legacy200HudLayout.AccScoreFontSprite, "100", 284f, -3f, -2, placements);
        // Widths: '1'=7, '0'=9, '0'=9 with spacing -2 => (7 - 2) + (9 - 2) + (9 - 2) - (-2) = 21 => penX = 284 - 10.5 = 273.5
        Check(laidOut == 3 && MathF.Abs(placements[0].PenX - 273.5f) < 1e-5f && placements[0].DrawY == 6f
            && MathF.Abs(placements[1].PenX - 278.5f) < 1e-5f && MathF.Abs(placements[2].PenX - 285.5f) < 1e-5f,
            "Centered score glyph pen layout");
        Check(Legacy200HudLayout.FallbackTintRgb(Legacy200HudLayout.AccScoreFontSprite) == 0xFFBFE9u
            && Legacy200HudLayout.FallbackTintRgb(Legacy200HudLayout.ExScoreFontSprite) == 0xABDFFFu,
            "Tinted sp_lg_combofont fallback colors");

        // Shell, borders & difficulty tab at 92px, 240px, and 320px
        var shell92 = Legacy200HudLayout.GetProxyShellGeometry(92);
        Check(shell92.LeftBorderX == 113 && shell92.RightBorderX == 207
            && shell92.PauseOuterBlackRect == new Rect(0, 1, 76, 15)
            && shell92.PauseInnerWhiteRect == new Rect(0, 2, 35, 13)
            && shell92.ScoreboardBlackRect == new Rect(249, 1, 71, 37)
            && shell92.ScoreboardLeftGradient.Bounds == new Rect(250, 8, 1, 23)
            && shell92.ScoreboardLeftGradient.TopRgb == 0xFF006Eu
            && shell92.ScoreboardLeftGradient.BottomRgb == 0x00FFFFu,
            "92px ProxyHud shell & scoreboard geometry");

        Span<Rect> borders = stackalloc Rect[4];
        Check(Legacy200HudLayout.BuildPlayfieldBorderRects(borders, 92) == 4
            && borders[0] == new Rect(113, 0, 1, 164) && borders[1] == new Rect(207, 0, 1, 164)
            && borders[2] == new Rect(0, 164, 114, 1) && borders[3] == new Rect(207, 164, 113, 1),
            "92px playfield border rects");
        Check(Legacy200HudLayout.BuildPlayfieldBorderRects(borders, 240) == 4
            && borders[0] == new Rect(39, 0, 1, 164) && borders[1] == new Rect(280, 0, 1, 164)
            && borders[2] == new Rect(0, 164, 40, 1) && borders[3] == new Rect(280, 164, 40, 1),
            "240px playfield border rects");
        Check(Legacy200HudLayout.BuildPlayfieldBorderRects(borders, 320) == 0,
            "320px full-width playfield clamps off-screen borders cleanly");

        Span<Legacy200ColoredRect> tab = stackalloc Legacy200ColoredRect[8];
        int tabCount92 = Legacy200HudLayout.BuildDifficultyTabRects(50f, Legacy200HudLayout.EncoreColorRgb, tab, out float tx92, out float ty92, 92);
        Check(tabCount92 == 8 && tx92 == 267f && ty92 == 155f && tab[5].Bounds == new Rect(208, 164, 112, 1),
            "92px difficulty tab connector at x=208");
        int tabCount240 = Legacy200HudLayout.BuildDifficultyTabRects(50f, Legacy200HudLayout.BackstageColorRgb, tab, out _, out _, 240);
        Check(tabCount240 == 8 && tab[5].Bounds == new Rect(262, 164, 58, 1),
            "240px difficulty tab switches cleanly when x <= connectorStartX (281)");

        Check(Legacy200HudLayout.DifficultyColorRgb("OPENING") == 0x00FF21u
            && Legacy200HudLayout.DifficultyColorRgb("MIDDLE") == 0x0094FFu
            && Legacy200HudLayout.DifficultyColorRgb("FINALE") == 0xFF0000u
            && Legacy200HudLayout.DifficultyColorRgb("ENCORE", backstage: false) == 0xB200FFu
            && Legacy200HudLayout.DifficultyColorRgb("ENCORE", backstage: true) == 0xFF006Eu
            && Legacy200HudLayout.DifficultyColorRgb("SHATTER") == 0x808080u
            && Legacy200HudLayout.DifficultyColorRgb("CUSTOM_DIFF", backstage: false, boundaryShatter: false) == 0xFFFFFFu,
            "Difficulty colors");
        Check(Legacy200HudLayout.AnimatedDifficultyFrame(1.25) == Legacy200HudLayout.AnimatedDifficultyFrame(1.25 + 0.001)
            && Legacy200HudLayout.AnimatedDifficultyFrame(1.25) is >= 0 and <= 25,
            "Deterministic 60Hz 17+++ AnimatedDifficultyFrame");
        Check(Legacy200HudLayout.FormatPaddedAccuracy(100) == "100.00%"
            && Legacy200HudLayout.FormatPaddedAccuracy(98.5) == " 98.50%"
            && Legacy200HudLayout.FormatPaddedAccuracy(0) == "  0.00%"
            && Legacy200HudLayout.ComboAnchor(2f) == new Legacy200SpriteTextAnchor("sp_lg_combofont", 160f, 3f, 0)
            && Legacy200HudLayout.ResolveJudgementSprite(1, legacyUi: true) == "sp_judgements"
            && Legacy200HudLayout.ResolveJudgementSprite(1, legacyUi: false) == "sp_judgements_2"
            && Legacy200HudLayout.ResolveJudgementSprite(2, legacyUi: false) == "sp_judgements",
            "Accuracy string_format(3,2), combo anchor, and style-1 sp_judgements swap rule");
    }

    static void CheckWidePlayfieldProxyAndMultiRateFeedback()
    {
        // Item 5: ProxyCrop & CompileProxyPass at playfieldWidth = 92 vs 240
        Check(ProxyCrop.Sample(false, 0, .08, 0, .35, .35, 92) == new ProxyCrop(113, 0, 208, 165), "92px default ProxyCrop");
        Check(ProxyCrop.Sample(false, 0, .08, 0, .35, .35, 240) == new ProxyCrop(39, 0, 282, 165), "240px default ProxyCrop [39, 282]");
        Check(ProxyCrop.Sample(false, 3, .08, 0, .35, .35, 240) == new ProxyCrop(36, 0, 285, 165), "240px ProxyCrop + shxa");
        Check(ProxyCrop.Sample(false, 0, .08, 0, 60, 260, 240) == new ProxyCrop(60, 0, 260, 165), "240px preserves custom prcl/prcr");

        static double NeutralMod(string name) => name switch
        {
            "przm" or "przmb" or "przmc" or "przx" or "przy" or "pra" => 1,
            "prct" => .08,
            "prcl" or "prcr" => .35,
            "shxs" or "shys" => .2,
            "shxp" or "shyp" => 10,
            "prtrD" => 320,
            _ => 0
        };
        var wideProxy = ProxyEffectFrame.Evaluate(0, false, false, false, 1, NeutralMod, playfieldWidth: 240);
        Check(wideProxy.SignedCrop == new ProxyCrop(39, 0, 282, 165), "ProxyEffectFrame.Evaluate forwards playfieldWidth=240");

        var draws92 = new List<RenderPipeline.ProxyQuadDraw>();
        var drawsDefault = new List<RenderPipeline.ProxyQuadDraw>();
        var stockProxy = ProxyEffectFrame.Evaluate(0, false, false, false, 1, NeutralMod);
        RenderPipeline.CompileProxyPass(drawsDefault, true, [stockProxy], 0.5, 1.0, 0.0, fieldOnly: false, clearFooter: false);
        RenderPipeline.CompileProxyPass(draws92, true, [stockProxy], 0.5, 1.0, 0.0, fieldOnly: false, clearFooter: false, playfieldWidth: 92);
        Check(drawsDefault.Count == draws92.Count, "playfieldWidth=92 draw count parity");
        for (int i = 0; i < drawsDefault.Count; i++)
            Check(drawsDefault[i] == draws92[i], "playfieldWidth=92 bit-identical ProxyQuadDraw");

        var draws240 = new List<RenderPipeline.ProxyQuadDraw>();
        RenderPipeline.CompileProxyPass(draws240, true, [wideProxy], 0.5, 1.0, 0.0, fieldOnly: false, clearFooter: false, playfieldWidth: 240);
        Check(draws240.Count == 5
            && draws240[0].SolidBlack && draws240[0].SourceRect == new System.Numerics.Vector4(0, 0, 320, 180)
            && draws240[1].SourceRect == new System.Numerics.Vector4(0, 0, 7, 180)
            && draws240[2].SourceRect == new System.Numerics.Vector4(313, 0, 320, 180)
            && draws240[3].SourceRect == new System.Numerics.Vector4(7, 165, 313, 180)
            && draws240[4].SourceRect == new System.Numerics.Vector4(39, 0, 282, 165),
            "playfieldWidth=240 CompileProxyPass exterior strips [0,7]/[313,320] and crop [39,282]");

        // Item 6: Multi-rate 30 / 60 / 120 FPS compensation verification (no naive double-stamping of current frame!)
        var decayOnly = new List<RenderPipeline.ProxyQuadDraw>();
        RenderPipeline.CompileProxyHistoryDecayPass(decayOnly, 0.8, beat: 1.0, playfieldWidth: 240);
        Check(decayOnly.Count == 4 && decayOnly[0].SolidBlack && MathF.Abs(decayOnly[0].Color.W - 0.2f) < 1e-6f
            && !decayOnly.Exists(d => d.SourceRect == new System.Numerics.Vector4(39, 0, 282, 165)),
            "CompileProxyHistoryDecayPass emits only decay underlays and zero playfield proxy quads");

        // Simulate trail energy & note-stamp counts across 60 FPS, 30 FPS, and 120 FPS over ticks 0..2 (hom = 0.8)
        // Impulse = 1.0 only at tick 0; tick 2 has a separate current-frame note impulse = 1.0 at a different Y slot.
        static (double TrailAtTick2, int Tick2NoteStamps, double TrailScale) SimulateRate(double[] frameTimes)
        {
            var ctrl = new NativeFeedbackController();
            var owner = new object();
            const double hom = 0.8;
            double committedTrail = 0, previousTrail = 0, workingTrail = 0;
            double committedScale = 1, previousScale = 1, workingScale = 1;
            int tick2Stamps = 0;

            static void StepDecayAndFeedback(ref double trail, ref double scale, double h)
            {
                // Underlay black decay (1 - h) leaves trail * h; Other_20 blends 0.96*h of 1.03x scaled snapshot
                trail *= h;
                if (RenderPipeline.TryComputeProxyFeedback(h, 0, out var fb))
                {
                    trail = trail * (1 - fb.Opacity) + trail * fb.Opacity;
                    scale *= RenderPipeline.FeedbackDraw.Scale;
                }
            }

            foreach (double t in frameTimes)
            {
                long targetTick = NativeFeedbackController.TickAt(t);
                var action = ctrl.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, owner, 0, t, hom, paused: false,
                    sampleHomAtTick: _ => hom);

                double currentTick0Impulse = targetTick == 0 ? 1.0 : 0.0;
                int currentTick2Stamp = targetTick == 2 ? 1 : 0;

                switch (action)
                {
                    case RealtimeFeedbackAction.OverlayFromBlack:
                        // Non-destructive tick-0 sub-frame: starts from black, does NOT overwrite committedTrail/committedScale!
                        workingTrail = currentTick0Impulse;
                        workingScale = 1.0;
                        if (RenderPipeline.TryComputeProxyFeedback(hom, 0, out _)) workingScale *= RenderPipeline.FeedbackDraw.Scale;
                        break;

                    case RealtimeFeedbackAction.OverlayPreviousHistory:
                        // Non-destructive tick-N sub-frame: starts from previousTrail, does NOT overwrite committedTrail/committedScale!
                        workingTrail = previousTrail;
                        workingScale = previousScale;
                        StepDecayAndFeedback(ref workingTrail, ref workingScale, hom);
                        workingTrail += currentTick0Impulse;
                        break;

                    case RealtimeFeedbackAction.AdvanceFromBlack:
                        workingTrail = 0;
                        workingScale = 1.0;
                        for (int s = 0; s < ctrl.StepCount - 1; s++)
                            StepDecayAndFeedback(ref workingTrail, ref workingScale, hom);
                        workingTrail += currentTick0Impulse;
                        tick2Stamps += currentTick2Stamp;
                        if (RenderPipeline.TryComputeProxyFeedback(hom, 0, out _)) workingScale *= RenderPipeline.FeedbackDraw.Scale;
                        committedTrail = workingTrail;
                        committedScale = workingScale;
                        break;

                    case RealtimeFeedbackAction.AdvanceFromHistory:
                        previousTrail = committedTrail;
                        previousScale = committedScale;
                        workingTrail = committedTrail;
                        workingScale = committedScale;
                        // Intermediate skipped ticks: decay + Other_20 ONLY (zero current-frame note stamps!)
                        for (int s = 0; s < ctrl.StepCount - 1; s++)
                            StepDecayAndFeedback(ref workingTrail, ref workingScale, hom);
                        // Final target tick: decay + current frame note stamp ONCE + Other_20
                        StepDecayAndFeedback(ref workingTrail, ref workingScale, hom);
                        workingTrail += currentTick0Impulse;
                        tick2Stamps += currentTick2Stamp;
                        committedTrail = workingTrail;
                        committedScale = workingScale;
                        break;
                }
            }
            return (workingTrail, tick2Stamps, workingScale);
        }

        var sim60 = SimulateRate([0.0, 1.0 / 60.0, 2.0 / 60.0]);
        var sim30 = SimulateRate([0.0, 2.0 / 60.0]);
        var sim120 = SimulateRate([0.0, 0.5 / 60.0, 1.0 / 60.0, 1.5 / 60.0, 2.0 / 60.0]);

        Check(sim60.Tick2NoteStamps == 1 && sim30.Tick2NoteStamps == 1 && sim120.Tick2NoteStamps == 1,
            "30/60/120 FPS each commit tick 2's playfield notes exactly once (never double-stamped)");
        Check(Math.Abs(sim30.TrailAtTick2 - sim60.TrailAtTick2) < 1e-12
            && Math.Abs(sim120.TrailAtTick2 - sim60.TrailAtTick2) < 1e-12
            && Math.Abs(sim30.TrailScale - sim60.TrailScale) < 1e-12
            && Math.Abs(sim120.TrailScale - sim60.TrailScale) < 1e-12,
            "30/60/120 FPS produce identical 60Hz trail decay and 1.03^3 zoom at tick 2");

        // Verify explicit 120 FPS tick-0 OverlayFromBlack and 30/20 FPS intermediate hom==0 truncation
        var rtMulti = new NativeFeedbackController();
        var sess = new object();
        Check(rtMulti.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, sess, 0, 0.0, 0.8, false) == RealtimeFeedbackAction.AdvanceFromBlack
            && rtMulti.StepFirstTick == 0 && rtMulti.StepCount == 1, "Tick 0 cold commit");
        Check(rtMulti.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, sess, 0, 0.008, 0.8, false) == RealtimeFeedbackAction.OverlayFromBlack
            && rtMulti.StepFirstTick == 0 && rtMulti.StepCount == 0 && rtMulti.LastTick == 0, "Tick 0 120FPS sub-frame returns OverlayFromBlack");
        Check(rtMulti.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, sess, 0, 2.0 / 60.0, 0.8, false, sampleHomAtTick: _ => 0.8) == RealtimeFeedbackAction.AdvanceFromHistory
            && rtMulti.StepFirstTick == 1 && rtMulti.StepCount == 2, "30FPS step 0->2 plans 2 ticks (1..2)");
        Check(rtMulti.PlanRealtimeStep(RenderPipeline.ProxyBoundary.BeforeRoom, sess, 0, 5.0 / 60.0, 0.8, false,
            sampleHomAtTick: tick => tick == 3 ? 0.0 : 0.8) == RealtimeFeedbackAction.AdvanceFromBlack
            && rtMulti.StepFirstTick == 4 && rtMulti.StepCount == 2,
            "Intermediate hom==0 at tick 3 truncates history and switches to AdvanceFromBlack starting at tick 4");
    }
}
