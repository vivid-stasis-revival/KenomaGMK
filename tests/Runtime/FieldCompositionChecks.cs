using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Effects;
using static KenomaGMK.Graphics.Scene.RenderPipeline;

internal static class FieldCompositionChecks
{
    sealed class Probe : IFieldTarget<int>
    {
        readonly List<string> steps = [];
        public void Notes() => steps.Add("notes");
        public void CompositeField(bool projected) => steps.Add(projected ? "project" : "copy");
        public void ClearField() => steps.Add("clear");
        public void ProxyHud() => steps.Add("hud");
        public void FixedHud(float opacity) => steps.Add("fixed" + (int)(opacity * 100));
        public void CompositeHud(float opacity) => steps.Add("blend" + (int)(opacity * 100));
        public bool HasImages(LayerRange range) => range.Includes(1000) || range.Includes(3000);
        public void Images(LayerRange range, bool onField) =>
            steps.Add((onField ? "field" : "world") + (range.Includes(1000) ? "A" : "") + (range.Includes(3000) ? "B" : ""));
        public void BindWorld() => steps.Add("bind");
        public void Subtitles() => steps.Add("text");
        public void Capture(int source, bool matchAlpha) => steps.Add("capture" + source + (matchAlpha ? "a" : ""));
        public int Project() { steps.Add("history"); return 2; }
        public int Resolve(int source, bool matchAlpha) { steps.Add("resolve" + source + (matchAlpha ? "a" : "")); return 3; }

        public void Expect(string expected)
        {
            string actual=string.Join(" ",steps);
            if (actual != expected) throw new InvalidDataException($"Field composition: {actual} != {expected}");
            steps.Clear();
        }
    }

    sealed class StageProbe : ISceneStageSink
    {
        public readonly List<string> Order = [];
        public void Draw(NativeSpriteCommand sprite) => Order.Add(sprite.Sprite);
        public void Draw(NativeTextCommand label) => Order.Add(label.Text);
        public void Draw(NativeLineCommand line) => throw new NotSupportedException();
        public void Draw(NativeRectCommand rect) => throw new NotSupportedException();
        public void Draw(NativeSurfaceCommand surface) => throw new NotSupportedException();
    }

    static void CheckStage()
    {
        var definition = new GimmickDefinition {
            Overlays = [new() { Sprite="rail", Depth=3 }, new() { Sprite="notes", Depth=2, NotesOnly=true },
                new() { Sprite="missing" }, new() { Sprite="front", Depth=-1 }],
            TextOverlays = [new() { Frames=["tail"], Depth=-2 }, new() { Frames=["tie"], Depth=3 },
                new() { Frames=["first"], Depth=5 }, new() { Frames=["hidden"], Alpha=0 }]
        };
        var scheduler = new GimmickDrawScheduler(definition);
        var map = new GimmickTimeline(new Chart(),new() { Duration=2 });
        var sink = new StageProbe();
        foreach (bool notes in new[] { true, false })
        {
            sink.Order.Clear();
            scheduler.Execute(map,.5,GimmickStages.Gui,notes, name=>name=="missing" ? 0 : 1,sink);
            if (string.Join(" ",sink.Order) != (notes ? "first rail tie notes front tail" : "first rail tie front tail"))
                throw new InvalidDataException("GUI depth merge: " + string.Join(" ",sink.Order));
        }
    }

    public static void Run()
    {
        CheckStage();
        var probe = new Probe();
        FieldComposition Plan(ProxyBoundary boundary, bool custom = false) =>
            new(boundary,PlanApplicationProxy(custom,boundary),false,true,.25,false);

        Plan(ProxyBoundary.None).Draw(probe);
        probe.Expect("notes copy clear hud fixed100 blend100 clear fieldAB copy bind text");
        Plan(ProxyBoundary.Field).Draw(probe);
        probe.Expect("notes project clear hud fixed100 blend75 clear fieldAB project bind text");
        var early = Plan(ProxyBoundary.BeforeRoom, true);
        early.Draw(probe);
        probe.Expect("notes copy clear hud blend100 bind text");
        if (early.Project(probe,1,false)!=3) throw new InvalidDataException("Early resolved target");
        probe.Expect("worldA capture1a history resolve2a bind fixed75 worldB");
        (Plan(ProxyBoundary.BeforeRoom) with { Inspecting=true }).Project(probe,1,false);
        probe.Expect("capture1 history resolve2 bind fixed0 clear fieldAB project");
        var late = Plan(ProxyBoundary.Draw74, true);
        late.Draw(probe);
        probe.Expect("notes copy clear hud fixed100 blend100 worldAB bind text");
        if (late.Project(probe,1,true)!=3) throw new InvalidDataException("Missing black resolve");
        probe.Expect("capture1a history resolve2a");
        if ((late with { ObjectShader=true }).Project(probe,1,true)!=2) throw new InvalidDataException("Unexpected extra resolve");
        probe.Expect("capture1a history");
        Plan(ProxyBoundary.AfterRoom).Project(probe,1,true);
        probe.Expect("capture1 history");
        Console.WriteLine("PASS field composition: proxy ownership, fixed HUD, depth 3000, Draw74");
    }
}
