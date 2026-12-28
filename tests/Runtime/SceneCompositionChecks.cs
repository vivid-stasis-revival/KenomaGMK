using KenomaGMK.Graphics.Scene;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Profiles;
using KenomaGMK.Runtime.Timeline;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using static KenomaGMK.Graphics.Scene.RenderPipeline;
using static KenomaGMK.Runtime.Effects.SceneComposition;

internal static class SceneCompositionChecks
{
    public static void Run()
    {
        ScenePlannerChecks.Run();
        FieldCompositionChecks.Run();
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Scene composition: " + message);
        }

        var sequence = new NativeSequenceDefinition
        {
            Sprites = new() { ["cg"]="image" }, Mods = new() { ["cgScale"]="x", ["cgAlpha"]="a" }
        };
        NativeSpriteCommand? Cg(double x,double a) =>
            KenomaGMK.Runtime.Sequence.NativeSequenceEmitter.Cg(sequence, key=>key=="x"?x:a);
        Check(Cg(0,1)==null && Cg(1,0)==null, "no shader pass for collapsed or hidden CG");
        Check(Cg(-.5,.75) is { FilterSourceTexture: true, Scale.X: -.125f, Alpha: .75f }, "mirrored local CG");
        var post = new GimmickShaderMode { Shader="one", Uniforms=new() { ["wave"]=[new()], ["phase"]=[new()] } };
        var local = new GimmickShaderMode { Shader="one", Uniforms=new() { ["phase"]=[new()] } };
        var scene = new GimmickDefinition { PostModes = new() { [0]=post } };
        NativeShaderPass? Local() => KenomaGMK.Runtime.Sequence.NativeSequenceEmitter.CgMaterial(
            scene, local, v=>ReferenceEquals(v,local.Uniforms["phase"][0]) ? 2 : 1);
        var cgPass=Local()!;
        Check(cgPass.Uniforms["wave"][0]==1 && cgPass.Uniforms["phase"][0]==2,"local uniform precedence");
        local.Shader="two";
        Check(!Local()!.Uniforms.ContainsKey("wave"),"no foreign material inheritance");

        double next = RoomFilterOrder.BeforeRailsPriority;
        foreach (var step in BeforeField)
        {
            if (step.Kind != Prelude.Images) continue;
            Check(step.Low == next && step.High > next, "non-contiguous pre-field depth");
            next = step.High;
        }
        Check(next == PlayfieldLayerBands.PreFieldMaxPriority, "missing last depth band");
        Check(!FixedHudInWorld(ProxyBoundary.BeforeRoom) && FixedHudInWorld(ProxyBoundary.AfterRoom)
            && FixedHudInWorld(ProxyBoundary.Field) && FixedHudInWorld(ProxyBoundary.None), "fixed HUD proxy boundary");

        var d = new GimmickDefinition { HudBeforePost = true, HudAfterPostWhenPositive = "gate" };
        var slots = new FrameStep[MaxFrameSteps];
        foreach (var composite in new string?[] { null, "desktop", "filter-chain" })
        foreach (bool cover in new[]{false,true})
        foreach (bool separate in new[]{false,true})
        foreach (bool early in new[]{false,true})
        {
            var desktop = composite == "desktop";
            d.CompositeAfterGui = cover && !desktop;
            var plan = Build(d, ProxyBoundary.None, composite, true, true, true, true, early, separate);
            var steps = CompileFrame(plan,slots).ToArray();
            var gui = Gui(plan,d,desktop).ToArray();
            int feedback = steps.Count(s => s.Pass is FramePass.DrawEndFeedback or FramePass.FinalGui)
                + gui.Count(b => b == GuiBand.Feedback)
                + (desktop ? steps.Count(s => s.Pass == FramePass.WorldComposite) : 0);
            Check(feedback == 1, $"feedback count {feedback} for {composite}/{cover}/{separate}/{early}");
            Check(gui[^1] == GuiBand.Cover && gui[^2] == GuiBand.WhiteFlash, "cover ordering");
            if (gui.Contains(GuiBand.Feedback))
                Check(Array.IndexOf(gui,GuiBand.Feedback)>Array.IndexOf(gui,GuiBand.Artwork), "switched fade order");
        }
        var plain = Build(null,ProxyBoundary.None,null,false,false,false,false,false);
        Check(Gui(plain,null,false)[1] == GuiBand.Feedback, "default feedback before artwork");
        // Drive the actual executor as well as the compiled plan. Scene bindings
        // record semantic steps without a device or a project-specific asset pack.
        var calls = new List<string>();
        var presentation=new ScenePresentation();
        var guiDefinition=new GimmickDefinition { Sequence = new NativeSequenceDefinition {
            Sprites=new() { ["cg"]="content" }, Mods=new() { ["cgScale"]="x" },
            EndFadeTime=1, EndFadeDuration=1, EndFadeTrigger="end" } };
        void Sample(double time,double trigger) => presentation.Evaluate(guiDefinition,time,
            _=>1,_=>0,_=>0,_=>trigger,_=>1,null,null,null,1,time,true);
        Sample(2,1000);
        var map=new GimmickTimeline(new Chart { ObjectName="obj_base_gimmick" }, new() {Duration=10});
        var view=new SceneView("obj_base_gimmick",new GameFxProfile(),ProxyBoundary.None,LogicalExtent,320)
            { Effects=false };
        var planned=ScenePlanner.Evaluate(new(map,0,0,0),view);
        var execution = new SceneExecution<int>(planned)
        {
            Capture=(x,_)=>x, Present=x=>x+1, RoomFilters=x=>x, Quantize=(x,_)=>x, ObjectShader=(x,_)=>x,
            Proxy=(x,_)=>x, Composite=(x,_,_,_)=>x, Desktop=x=>x,
            Background=_=>calls.Add("clear"), Mask=_=>calls.Add("mask"), Room=_=>calls.Add("room"),
            Backdrop=new()
            {
                BindWorld=()=>calls.Add("bind"), Checker=i=>calls.Add("checker"+i),
                Backing=_=>calls.Add("backing"), MaskStars=()=>calls.Add("stars"),
                Dust=front=>calls.Add(front?"burst":"dust"), Jacket=_=>calls.Add("jacket"),
                ConfiguredJacket=()=>throw new Exception("no jacket behavior"),
                Filter=(_,_,_)=>throw new Exception("no active filters")
            },
            Components=s=>calls.Add(s.ToString()),
            Images=(_,_)=>calls.Add("image"), Stage=calls.Add,
            FieldDecorations=()=>calls.Add("sides"), Slashes=()=>calls.Add("slash"), Fireworks=()=>calls.Add("fire"),
            Playfield=_=>calls.Add("notes"), Foreground=_=>calls.Add("foreground"), BindAfterEffects=_=>calls.Add("fx"),
            BeginGui=_=>calls.Add("gui"), Artwork=()=>calls.Add("art"), Presentation=presentation,
            PresentationTarget=new(c=>calls.Add(c.Sprite),_=>calls.Add("ui"),_=>calls.Add("custom"),
                r=>calls.Add(r.ColorBgr==0 ? "story" : r.Rect.X<0 ? "ending" : "flash"),_=>calls.Add("text")),
            EndGui=()=>calls.Add("end"), Feedback=_=>calls.Add("late"), GuiFeedback=()=>calls.Add("score")
        };
        Check(execution.Render(42)==43 && calls.SequenceEqual(new[] {
            "clear","BeforeMask","room","AfterRoom","checker0","stars","before-jacket","BeforeJacket","dust","BackParticles",
            "jacket","after-jacket","AfterJacket","bind","FrontParticles","image","checker1","image",
            "before-rails","image","sides","before-playfield","BeforePlayfield","image","slash",
            "image","fire","NeutralSlashes","image","notes","foreground","before-post","BeforePost","gui","EarlyGui",
            "score","art","Gui","content","EndingGui","ending","story","flash","Cover","end"
        }), "shared scene execution order");
        calls.Clear();
        Sample(.3,double.PositiveInfinity);
        execution.Render(42);
        Check(!calls.Contains("ending") && !calls.Contains("story"),"seek clears stale GUI bands");
        calls.Clear();
        Sample(2,double.PositiveInfinity);
        execution.Render(42);
        Check(!calls.Contains("ending"),"automatic triggers must not synthesize an authored end fade");
        Console.WriteLine("PASS SceneComposition: depth continuity, proxy HUD and feedback routing");
    }
}
