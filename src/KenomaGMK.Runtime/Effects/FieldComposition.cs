using KenomaGMK.Graphics.Scene;
using static KenomaGMK.Graphics.Scene.RenderPipeline;

namespace KenomaGMK.Runtime.Effects;

/// <summary>Device operations for the field and two proxy surfaces. No image or
/// history handle is retained by the planner. A target can belong to one seat or worker.</summary>
public interface IFieldTarget<TImage>
{
    void Notes();
    void CompositeField(bool projected);
    void ClearField();
    void ProxyHud();
    void FixedHud(float opacity);
    void CompositeHud(float opacity);
    bool HasImages(LayerRange range);
    void Images(LayerRange range, bool onField);
    void BindWorld();
    void Subtitles();
    void Capture(TImage source, bool matchAlpha);
    TImage Project();
    TImage Resolve(TImage source, bool matchAlpha);
}

/// <summary>Shared ordering across field-only, early application, native late
/// and Draw_74 proxies. Fixed HUD must never enter early proxy history.</summary>
public readonly record struct FieldComposition(
    ProxyBoundary Boundary, ApplicationProxyPlan Proxy, bool ObjectShader,
    bool WorldSubtitles, double Hom, bool Inspecting)
{
    public static FieldComposition From(in ScenePlan plan, bool inspecting = false) =>
        new(plan.Policy.ProxyBoundary, plan.ApplicationProxy, plan.Frame.ObjectShader,
            plan.Playfield.DrawWorldSubtitles, plan.Backdrop.Sample.Mod("hom"), inspecting);

    static readonly LayerRange Foreground = new(PlayfieldLayerBands.BeforeHudMaxPriority, double.PositiveInfinity);

    public void Draw<TImage>(IFieldTarget<TImage> target)
    {
        bool project = Boundary == ProxyBoundary.Field;
        bool fixedHud = SceneComposition.FixedHudInWorld(Boundary);
        target.Notes();
        target.CompositeField(project);
        target.ClearField();
        target.ProxyHud();
        if (fixedHud) target.FixedHud(1);
        target.CompositeHud(project ? (float)(1 - Hom) : 1);
        if (Proxy.Draw74)
            target.Images(Foreground, false); // the late pass transforms it once
        else if (fixedHud && target.HasImages(Foreground))
            DrawForeground(target, Foreground, project);
        target.BindWorld();
        if (WorldSubtitles) target.Subtitles();
    }

    static void DrawForeground<TImage>(IFieldTarget<TImage> target, LayerRange range, bool projected)
    {
        target.ClearField();
        target.Images(range, true);
        target.CompositeField(projected);
    }

    public TImage Project<TImage>(IFieldTarget<TImage> target, TImage input, bool late)
    {
        if (!late && Proxy.MatchAlpha)
        {
            var inside = new LayerRange(Foreground.Minimum, Proxy.RemainingPriority);
            if (target.HasImages(inside)) target.Images(inside, false);
        }
        target.Capture(input, Proxy.MatchAlpha);
        TImage proxy = target.Project();
        if (late) return Proxy.ResolveOverBlack(ObjectShader) ? target.Resolve(proxy,true) : proxy;

        var world = target.Resolve(proxy,Proxy.MatchAlpha);
        target.BindWorld();
        target.FixedHud(Inspecting ? 0 : (float)Math.Clamp(1-Hom,0,1));
        var remaining = new LayerRange(Proxy.RemainingPriority, double.PositiveInfinity);
        if (target.HasImages(remaining))
        {
            if (Proxy.MatchAlpha) target.Images(remaining,false);
            else DrawForeground(target,remaining,true);
        }
        return world;
    }
}
