using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Interludes;
using KenomaGMK.Runtime.Sequence;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Effects;

/// <summary>Device/atlas bindings only. The caller cannot reorder CG, story and fade passes.</summary>
public readonly record struct PresentationTarget(
    Action<NativeSpriteCommand> NativeSprite, Action<NativeSpriteCommand> UiSprite,
    Action<NativeSpriteCommand> CustomSprite, Action<NativeRectCommand> Rectangle,
    Action<NativeTextCommand> Text);

/// <summary>One reusable command list per seat/export worker. All time arguments are
/// absolute. No opacity, episode or interlude state survives a seek.</summary>
public sealed class ScenePresentation
{
    enum Atlas { Native, Ui, Custom }
    readonly record struct Sink(PresentationTarget Target, Atlas Source) : ISceneStageSink
    {
        public void Draw(NativeSpriteCommand sprite) =>
            (Source switch { Atlas.Ui => Target.UiSprite, Atlas.Custom => Target.CustomSprite,
                Atlas.Native => Target.NativeSprite, _ => throw new InvalidOperationException() })(sprite);
        public void Draw(NativeRectCommand rect) => Target.Rectangle(rect);
        public void Draw(NativeTextCommand text) => Target.Text(text);
        public void Draw(NativeLineCommand line) => throw new InvalidOperationException("Unsupported presentation line");
        public void Draw(NativeSurfaceCommand surface) => throw new InvalidOperationException("Unsupported presentation surface");
    }

    sealed class Group
    {
        public readonly List<NativeSpriteCommand> Sprites = [];
        public readonly List<NativeRectCommand> Rects = [];
        public readonly List<NativeTextCommand> Text = [];
        readonly SceneFrame frame;
        public Group() => frame = new(0,0,false,false,[],Empty,Sprites,[]) { Rectangles=Rects, Text=Text };
        public void Clear() { Sprites.Clear(); Rects.Clear(); Text.Clear(); }
        public void Draw(string stage, List<SceneStageCommand> scratch, Sink sink)
        {
            if (Sprites.Count + Rects.Count + Text.Count > 0) frame.ExecuteStage(stage,scratch,sink);
        }
    }

    static readonly IReadOnlyDictionary<string,double> Empty = new Dictionary<string,double>();
    readonly Group portraits = new(), dialogue = new(), blip = new(), episode = new(), interlude = new(), interludeText = new();
    readonly List<SceneStageCommand> scratch = [];
    NativeSpriteCommand? cg;
    NativeRectCommand? fade, flash;

    public void Evaluate(GimmickTimeline timeline, double seconds, double delayMs, Func<string,double> mod,
        Func<GimmickScalar,double> scalar, Func<string,float> width, NativeStoryContext? context,
        NativeSequenceDefinition? episodeSequence, NativeInterludeState? pause)
    {
        var definition = timeline.Native?.Data;
        double beatClock = seconds - delayMs/1000;
        Evaluate(definition,seconds,mod,scalar,key=>timeline.SequenceTriggerMs(key,delayMs),
            key=>timeline.AuthoredTriggerMs(key,delayMs),width,context,episodeSequence,pause,
            timeline.IsCustomGimmick ? CustomGimmickEmitter.EndBlipBirth(timeline.Callbacks,beatClock) : null,
            beatClock,!timeline.IsCustomGimmick && definition?.UseCommonWhiteFlash != false && definition?.Desktop == null);
    }

    internal void Evaluate(GimmickDefinition? definition, double seconds, Func<string,double> mod,
        Func<GimmickScalar,double> scalar, Func<string?,double> triggerMs, Func<string?,double> authoredTriggerMs,
        Func<string,float> width, NativeStoryContext? context, NativeSequenceDefinition? episodeSequence,
        NativeInterludeState? pause, double? blipBirth, double customSeconds, bool commonFlash)
    {
        portraits.Clear(); dialogue.Clear(); blip.Clear(); episode.Clear(); interlude.Clear(); interludeText.Clear();
        cg = null;
        fade = null;
        var white = commonFlash ? mod("wflash") : 0;
        flash = white > 0 ? new(new(0,0,320,180),0xffffff,(float)Math.Min(1,white),GimmickStages.Gui) : null;
        double ms = seconds * 1000;
        if (definition?.Sequence is {} sequence)
        {
            if (NativeSequenceEmitter.Cg(sequence,mod) is {} art)
                cg = art with { Effect=NativeSequenceEmitter.CgMaterial(definition,sequence.CgEffect,scalar) };
            if (sequence.SceneActions.Count > 0)
                NativeSequenceEmitter.AppendPortraits(sequence.SceneActions,
                    (at,key)=>key==null ? at*1000 : Math.Max(at*1000,triggerMs(key)),
                    ms,portraits.Sprites,portraits.Rects);
            if (sequence.Story.Count > 0)
                Story(dialogue,NativeStoryState.Sample(sequence,seconds,key=>triggerMs(key)<=ms,width,context),width);
            // Automatic dialogue triggers cannot authorize a chart-authored end fade.
            fade = NativeSequenceEmitter.EndFade(sequence,ms,authoredTriggerMs);
        }
        int order=0;
        NativeBehaviorEmitter.EmitEndBlip(blipBirth,customSeconds,blip.Sprites,blip.Rects,ref order);
        if (episodeSequence!=null)
            Story(episode,NativeStoryState.Sample(episodeSequence,seconds,static _=>true,width),width);
        if (pause!=null)
        {
            NativeInterludeEmitter.AppendScene(pause,interlude.Sprites,interlude.Rects);
            if (!pause.Resumed)
                Story(interludeText,NativeStoryState.Sample(pause.Sequence,pause.Age,static _=>true,width,context),width);
        }
    }

    static void Story(Group group, NativeStoryState? state, Func<string,float> width) =>
        NativeSequenceEmitter.AppendStoryBox(state,width,group.Sprites,group.Text);

    internal void Background(PresentationTarget target) =>
        portraits.Draw(GimmickStages.BeforeRails,scratch,new(target,Atlas.Native));
    internal void Content(PresentationTarget target)
    {
        if (cg!=null) target.NativeSprite(cg);
        portraits.Draw(GimmickStages.Gui,scratch,new(target,Atlas.Native));
        dialogue.Draw(GimmickStages.Gui,scratch,new(target,Atlas.Ui));
    }
    internal void Ending(PresentationTarget target)
    {
        if (fade!=null) target.Rectangle(fade);
    }
    internal void Overlays(PresentationTarget target)
    {
        blip.Draw(GimmickStages.Gui,scratch,new(target,Atlas.Custom));
        episode.Draw(GimmickStages.Gui,scratch,new(target,Atlas.Ui));
        interlude.Draw(GimmickStages.Gui,scratch,new(target,Atlas.Native));
        interludeText.Draw(GimmickStages.Gui,scratch,new(target,Atlas.Ui));
    }
    internal void WhiteFlash(PresentationTarget target)
    {
        if (flash!=null) target.Rectangle(flash);
    }
}
