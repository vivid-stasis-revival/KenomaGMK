using System.Numerics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Sequence;

namespace KenomaGMK.Runtime.Interludes;

/// <summary>实时游玩交互式插段状态机与公共插段命令生成器。</summary>
public sealed class NativeInterludeController
{
    sealed class Playback(NativeInterludeDefinition definition, double songTimeMs, int instanceId)
    {
        public readonly NativeInterludeDefinition Definition = definition;
        public readonly int InstanceId = instanceId;
        public readonly double SongTimeMs = songTimeMs;
        public double TimeMs, StepStartMs;
        public int Step = -1;
        public bool Hold = true, RevealAll, Finished;
        public readonly List<NativeSequenceDefinition.SequenceStoryCue> Story = [];
        public readonly List<NativeSequenceDefinition.SceneAction> Actions = [];
        public readonly List<NativeInterludeAudioCommand> Audio = [];
        public NativeInterludeStep? Current => Step >= 0 && Step < Definition.Steps.Count ? Definition.Steps[Step] : null;
    }

    readonly HashSet<(string, int)> consumed = [];
    Playback? current;
    bool maximizeApplication;

    public bool Active => current is { Finished: false };
    public bool HoldRequested => current is { Finished: false, Hold: true };
    public bool ResumeRequested => current is { Hold: false };
    public bool Finished => current?.Finished ?? false;
    public bool MaximizeApplication => maximizeApplication;

    public NativeInterludeFrame? CurrentFrame => current is { } p
        ? new(p.Definition.Trigger, p.Step, p.Hold && !p.Finished,
            p.Current?.Text != null && p.Current.Duration == null, p.TimeMs, p.Audio.ToArray())
        { InstanceId = p.InstanceId, SongTimeMs = p.SongTimeMs, MaximizeApplication = maximizeApplication }
        : null;

    public void Reset()
    {
        current = null;
        consumed.Clear();
        maximizeApplication = false;
    }

    public void TryStart(GimmickDefinition? definition, IReadOnlyList<NativeEffectEvent> events, double songTimeMs, bool replayingHistory)
    {
        if (Active || definition?.Interludes is not { Count: > 0 } declarations) return;
        foreach (var e in events)
        {
            foreach (var parsed in declarations)
            {
                string trigger = parsed.Trigger;
                if (e.Name != trigger || consumed.Contains((trigger, e.SourceOrder))) continue;
                double earliest = (parsed.StartSongTime ?? 0) * 1000;
                if (songTimeMs < Math.Max(e.TimeMs, earliest)) continue;
                consumed.Add((trigger, e.SourceOrder));
                if (replayingHistory) continue;
                current = new(parsed, songTimeMs, e.SourceOrder);
                EnterStep();
                return;
            }
        }
    }

    void EnterStep()
    {
        if (current is not { } p) return;
        p.Step++;
        p.StepStartMs = p.TimeMs;
        p.RevealAll = false;
        if (p.Current is not { } step)
        {
            p.Hold = false;
            p.Finished = true;
            return;
        }
        if (step.Text != null)
            p.Story.Add(new(p.TimeMs / 1000.0, "", step.Speaker, step.Text));
        foreach (var action in step.Actions)
        {
            switch (action.Kind)
            {
                case "resume": p.Hold = false; break;
                case "pause": p.Hold = true; break;
                case "maximize-resolution": maximizeApplication = true; break;
                case "reset-resolution": maximizeApplication = false; break;
                case "clear-text": p.Story.Add(new(p.TimeMs / 1000.0, "", "", "", Clear: true)); break;
                case "bgm":
                case "bgm-stop":
                case "audio":
                case "sound":
                case "stop-audio":
                case "audio-stop":
                case "bgm-fade":
                case "audio-pitch":
                    p.Audio.Add(new(p.Audio.Count, action.Kind, action.Path, (float)action.Gain, action.Loop, p.TimeMs)
                    {
                        Channel = action.Id ?? (action.Kind is "sound" or "audio" ? "sfx:" + p.Audio.Count : "bgm"),
                        DurationMs = action.Duration * 1000,
                        From = action.From,
                        To = action.To
                    });
                    break;
                default:
                    p.Actions.Add(new(p.TimeMs / 1000.0, "", action));
                    break;
            }
        }
    }

    public void Advance(double deltaMs, bool confirm)
    {
        if (!Active || current is not { } p) return;
        p.TimeMs += Math.Max(0, deltaMs);
        for (int guard = 0; guard < 4096 && p.Current is { } step; guard++)
        {
            if (step.Text != null && step.Duration == null)
            {
                if (!confirm) break;
                bool complete = InterludeTiming.FullyRevealed(step.Text, p.TimeMs - p.StepStartMs, p.RevealAll);
                confirm = false;
                if (!complete) { p.RevealAll = true; break; }
                EnterStep();
                continue;
            }
            double duration = (step.Duration ?? step.Actions.Select(a => a.Duration).DefaultIfEmpty(0).Max()) * 1000;
            if (p.TimeMs - p.StepStartMs < duration) break;
            EnterStep();
        }
    }

    public void AppendCommands(
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        List<NativeTextCommand> text,
        Func<string, float> measureStoryWidth,
        NativeStoryContext? storyContext)
    {
        if (!Active || current is not { } p) return;
        var sequence = new NativeSequenceDefinition
        {
            SceneActions = p.Actions,
            Story = p.Story,
            StoryWindows = [new("", 0, ExitFrom: 122, ExitSeconds: 1)]
        };
        if (p.Definition.BackgroundSprite is { } background)
        {
            sprites.Add(new(background, Vector2.Zero, Vector2.One, 0, 1, 0, 0xFFFFFF, GimmickStages.BeforeRails, 900, 0, false)
            { StretchToScreen = true });
        }
        NativeSequenceEmitter.AppendPortraits(sequence.SceneActions, (s, _) => s * 1000.0, p.TimeMs, sprites, rects);
        var state = NativeStoryState.Sample(sequence, p.TimeMs / 1000.0, _ => true, measureStoryWidth, storyContext);
        if (state != null)
        {
            if (p.RevealAll)
            {
                int total = state.Lines.Sum(l => l.Length);
                state = state with { VisibleCharacters = total };
            }
            NativeSequenceEmitter.AppendStoryBox(state, measureStoryWidth, sprites, text);
        }
        if (p.Current?.Text is { } dialogue && InterludeTiming.FullyRevealed(dialogue, p.TimeMs - p.StepStartMs, p.RevealAll))
        {
            sprites.Add(new("sp_dialoguearrows", new(307, 172), Vector2.One, 0, 1, (int)(p.TimeMs / 500) % 2,
                0xFFFFFF, GimmickStages.Gui, -3001, 0, false) { DrawOrder = 940000 });
        }
    }
}

/// <summary>离线/固定调度版插段命令生成器（供 K/G 从 NativeInterludeState 生成与 NVS 完全一致的绘制命令）。</summary>
public static class NativeInterludeEmitter
{
    public static void AppendState(
        NativeInterludeState? state,
        Func<string, float> measureStoryWidth,
        NativeStoryContext? storyContext,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        List<NativeTextCommand> text)
    {
        if (state == null || state.Resumed) return;
        AppendScene(state, sprites, rects);
        var story = NativeStoryState.Sample(state.Sequence, state.Age, _ => true, measureStoryWidth, storyContext);
        NativeSequenceEmitter.AppendStoryBox(story, measureStoryWidth, sprites, text);
    }

    /// <summary>Emit background, portraits and tint without the separate story/HUD atlas.</summary>
    public static void AppendScene(NativeInterludeState state, List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects)
    {
        // After resume KG may composite the residual tint on live gameplay without replacing its background.
        if (!state.Resumed)
        {
            rects.Add(new(new(0, 0, 320, 180), 0, 1, GimmickStages.Gui) { DrawOrder = 899000 });
            if (state.BackgroundSprite is { } bg)
            {
                sprites.Add(new(bg, Vector2.Zero, Vector2.One, 0, 1, 0, 0xFFFFFF, GimmickStages.Gui, 900, 0, false)
                { StretchToScreen = true, DrawOrder = 899500 });
            }
            foreach (var p in state.Portraits)
            {
                sprites.Add(new(p.Sprite, new((float)p.X, (float)p.Y), new((float)(p.Scale * (p.Mirror ? -1 : 1)), (float)p.Scale),
                    0, (float)p.Alpha, p.Frame, 0xFFFFFF, GimmickStages.Gui, -2000, 0, false) { DrawOrder = 900000, LinearSampling=true });
            }
        }
        if (state.TintAlpha > 0)
            rects.Add(new(new(0, 0, 320, 180), state.TintColorBgr, (float)state.TintAlpha, GimmickStages.Gui) { DrawOrder = 910000 });

    }
}
