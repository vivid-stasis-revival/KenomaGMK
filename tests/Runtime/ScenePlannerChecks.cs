using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Profiles;
using KenomaGMK.Runtime.Timeline;
using static KenomaGMK.Graphics.Scene.RenderPipeline;

internal static class ScenePlannerChecks
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException("ScenePlanner: " + message);
    }

    internal static void Run()
    {
        var chart = new Chart { ObjectName = "obj_custom_gimmick" };
        void Set(string name, double value) =>
            chart.Mods.Add(new ModEvent(0, 0, "linear", value, value, name, -1, chart.Mods.Count));
        Set("ditortedBG_alp", .5);
        Set("BG_blurRadius", 6);
        Set("fx_crt", 1);
        var timeline = new GimmickTimeline(chart, new()
        {
            Duration = 3, BaseBpm = 120,
            Config = (key, fallback) => key is "PIXELIZED_CUSTOM_SHADER" or "ENABLE_NON_BASE_FX" or "ENABLE_DISTORT_BG" || fallback
        });
        var sample = new SceneSample(timeline, 1.125, 1, 1.25, 125);
        var view = new SceneView(chart.ObjectName, new GameFxProfile(), ProxyBoundary.Draw74, SourceGrid(1280), 320)
        {
            HasProxyEvents = true, NonBaseEffects = true, DistortBackground = true
        };
        foreach (bool early in new[] { true, false })
        foreach (bool gameplay in new[] { true, false })
        {
            var plan = ScenePlanner.Evaluate(sample,view with { JacketGlow=early, GameplayGlow=gameplay });
            Check(plan.Application == LogicalExtent && plan.Presentation.Output == view.Drawable, "independent grids");
            Check(plan.Frame.LateProxy && plan.Frame.PostAfterProxy && plan.ApplicationProxy.MatchAlpha, "Draw74");
            Check(plan.Post.Crt && plan.Post.Pixelized && plan.Post.Passes[0].Uniforms["time"][0]==sample.SongSeconds,
                "control and song clocks");
            Check(plan.Backdrop.BackingAlpha == 127d/255, "backing quantization");
            var calls = new List<string>();
            plan.Backdrop.Draw(new()
            {
                BindWorld=()=>{}, Backing=_=>calls.Add("base"), Checker=_=>{}, MaskStars=()=>{}, Dust=_=>{},
                ConfiguredJacket=()=>throw new Exception("no native jacket"),
                Jacket=pose=>
                {
                    Check(pose.Masked && pose.Bounds.W==320 && pose.Frame(4)==3, "masked animated cover");
                    calls.Add("cover");
                },
                Filter=(pass,_,_)=>calls.Add(pass.Shader)
            },false,(_,_)=>{},_=>{},_=>{});
            Check(calls.SequenceEqual(early
                ? new[] { "base", "cover", BuiltinMaterial.LargeBlur }
                : new[] { "base", BuiltinMaterial.LargeBlur, "cover" }), "chart depth is independent of player glow");
        }
        var software = ScenePlanner.Evaluate(sample,view with { Effects=false, DynamicResolution=false });
        Check(!software.Frame.ObjectShader && !software.Frame.RoomFilters && !software.Frame.Quantize,
            "disabled material pipeline");
        Check(!ScenePlanner.Evaluate(sample,view with { NonBaseEffects=false }).Post.Crt, "CRT gate");
        var material = ScenePlanner.Evaluate(sample,view).Post;
        var history = new List<(string Action,int From,int To)>();
        material.DrawMain(10,11,view.Drawable,sample.Mod,static x=>x,()=>1,
            slot=>slot==Attachment.FilterA?2:3,
            (target,source)=>history.Add(("copy",source,target)),
            (target,source,_)=>history.Add(("main",source,target)),
            (target,source,_)=>history.Add(("crt",source,target)));
        Check(history[0]==("main",10,1) && history[1]==("copy",1,2) && history[2]==("crt",2,3)
            && history[^1].To==11 && history.All(h=>h.From!=h.To), "pixelize before CRT and avoid target alias");
        var modes = new GimmickDefinition
        {
            PostModes={ [0]=new() { Shader="selected" } },
            PostPasses=[new() { Shader="second" },new() { Shader="last" }]
        };
        ScenePostProgram Select(double selector)
        {
            var passes=FrameBinding.EvaluatePostMaterials("native",modes,true,0,_=>selector,_=>0,
                out var invalid,out var selected,false);
            return new(Array.ConvertAll(passes,RoomEffectEvaluator.ToShaderPass),selected,invalid,true,false,false);
        }
        void Native(double selector) => Select(selector).DrawNative(modes,10,11,i=>i,static x=>x,
            (target,source)=>history.Add(("copy",source,target)),
            (target,source,mode,pass)=>
            {
                Check(mode.Shader==pass.Shader,"wrong shader binding");
                history.Add((mode.Shader,source,target));
            });
        history.Clear();
        Native(0);
        Check(history.SequenceEqual([("selected",10,0),("second",0,1),("last",1,11)]),"native post chain");
        history.Clear();
        Native(.5);
        Check(history.SequenceEqual([("copy",10,11)]),"invalid selector must not replay old pixels");
        Console.WriteLine("PASS ScenePlanner: calibrated clocks, jacket depth, Draw74, CRT and shader binding");
    }
}
