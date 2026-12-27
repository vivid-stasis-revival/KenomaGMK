using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Effects;

/// <summary>Logical destination and sampling of a jacket. The resource owner may
/// supply a single image or a horizontal animation strip with the same pose.</summary>
public readonly record struct JacketPose(bool Masked, Rect Bounds, uint Rgb, double Seconds)
{
    public int Frame(int count) => count <= 1 ? 0 : (int)Math.Floor(Math.Max(0,Seconds)*60) % count;
}

/// <summary>Device operations at the backdrop boundary. No host-supplied depth
/// cutoffs, filter names, or calls to the other render passes.</summary>
public sealed class BackdropTarget
{
    public required Action BindWorld { get; init; }
    public required Action<double> Backing { get; init; }
    public required Action<int> Checker { get; init; }
    public required Action MaskStars { get; init; }
    public required Action<bool> Dust { get; init; }
    public required Action<JacketPose> Jacket { get; init; }
    public required Func<bool> ConfiguredJacket { get; init; }
    public required Action<NativeShaderPass,GameFxProfile.Layer?,bool> Filter { get; init; }
    public Action? SequenceSlashes { get; init; }
}

/// <summary>World drawing between the room background and rails. The jacket,
/// blur and VSP images share one depth cursor, even when effects are disabled.</summary>
public readonly record struct SceneBackdrop(SceneSample Sample, SceneView View)
{
    public bool Custom => Sample.Timeline.IsCustomGimmick;
    public bool SeparateMask => Custom && !Sample.Timeline.LegacyParticlesAt(Sample.ControlSeconds);
    public bool Distort => Custom && View.DistortBackground;
    public bool Early => JacketAssets.BeforeParticleGlow(View.ObjectName, View.JacketGlow);
    public double BackingAlpha => Distort
        ? Math.Floor(Math.Clamp(Sample.Mod("ditortedBG_alp"),0,1)*255)/255 : 0;

    public JacketPose? Jacket
    {
        get
        {
            var map = Sample.Timeline;
            var def = map.Native?.Data;
            if (map.LegacyParticlesAt(Sample.ControlSeconds) || def?.DisableJacketMultiply == true ||
                def?.Desktop != null || Sample.SongSeconds >= (def?.Sequence?.JacketEndTime ?? double.PositiveInfinity) ||
                (map.Tracks.ContainsKey(("native_jacket_enabled",-1)) && Sample.Mod("native_jacket_enabled")==0))
                return null;
            uint tint = Distort ? (uint)Math.Clamp(Sample.Mod("ditortedBG_col_rgb"),0,0xffffff) : 0xffffff;
            return new(Custom,Custom ? new(0,0,320,180) : new(-50,-50,420,268),tint,Sample.SongSeconds);
        }
    }

    public NativeShaderPass? Material(GameFxProfile.Layer layer, bool history = false) =>
        View.Effects ? RoomEffectEvaluator.EvaluateBackdropPass(layer,Sample.RoomSeconds,Custom,
            View.NonBaseEffects,Sample.Timeline.Native?.UseNativeColorControls==true,
            Sample.Timeline.Native?.Data?.UseRecolorTint==true,View.GameplayGlow,Sample.Mod,history) : null;

    void Background(BackdropTarget target,RoomEffectEvaluator.BackgroundStage stage)
    {
        if (!View.Effects || !Distort) return;
        var passes = new List<NativeShaderPass>(1);
        RoomEffectEvaluator.EvaluateBackgroundPasses(View.Fx,Sample.RoomSeconds,Custom,View.NonBaseEffects,
            Sample.Timeline.Native?.UseNativeColorControls==true,Sample.Timeline.Native?.Data?.UseRecolorTint==true,
            true,Sample.Mod,passes,stage);
        foreach (var pass in passes) target.Filter(pass,null,false);
    }

    internal void Draw(BackdropTarget target, bool mask, Action<double,double> images,
        Action<GimmickComponentStage> components, Action<string> stage)
    {
        var plan = this;
        var def = Sample.Timeline.Native?.Data;
        if (View.Fx.HasOpaqueGameplayBackground)
        {
            var range = RoomFilterOrder.GameplayBackgroundImages;
            images(range.Minimum,range.Maximum);
        }
        if (BackingAlpha is > 0 and var alpha) target.Backing(alpha);
        target.Checker(0);
        if (!mask) target.MaskStars();
        stage(GimmickStages.BeforeJacket);
        components(GimmickComponentStage.BeforeJacket);
        if (def?.Sequence?.SlashesBeforeJacket==true) target.SequenceSlashes?.Invoke();
        target.Dust(false);
        components(GimmickComponentStage.BackParticles);
        if (!Custom && !(def?.HasBehavior("multiply-jacket")==true && target.ConfiguredJacket())
            && Jacket is {} stock) target.Jacket(stock);
        stage(GimmickStages.AfterJacket);
        components(GimmickComponentStage.AfterJacket);
        if (def?.BurstAfterJacket==true) target.Dust(true);
        target.BindWorld();

        void JacketLayer()
        {
            if (plan.Jacket is {} pose) target.Jacket(pose);
            plan.Background(target,RoomEffectEvaluator.BackgroundStage.JacketHeatHaze);
            target.BindWorld();
        }
        void Blur()
        {
            plan.Background(target,RoomEffectEvaluator.BackgroundStage.Blur698);
            target.BindWorld();
        }
        void Filter(GameFxProfile.Layer layer)
        {
            bool keep=layer.Name=="glow" && plan.View.KeepBackdropHistory;
            if (plan.Material(layer,keep) is {} pass) target.Filter(pass,layer,keep);
        }
        RoomFilterOrder.DrawBackdrop(View.Fx.Layers,
            static l=>RoomFilterOrder.Band(l.Name,l.Depth),static l=>l.Depth,
            Filter,images,()=>components(GimmickComponentStage.FrontParticles),()=>target.Checker(1),
            lateJacket: Custom && !Early ? JacketLayer : null,
            blur698: View.Effects && Distort && Sample.Mod("BG_blurRadius")!=0 ? Blur : null,
            earlyJacket: Custom && Early ? JacketLayer : null,
            gameplayBackground: View.Fx.HasOpaqueGameplayBackground);
    }
}
