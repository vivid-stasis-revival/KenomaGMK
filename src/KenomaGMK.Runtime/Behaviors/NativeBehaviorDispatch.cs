using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using static KenomaGMK.Runtime.Behaviors.NativeBehaviorEmitter;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>Commands driven entirely by the current mod values and event history.
/// The stepped and random-access runtimes own only their different state sources.</summary>
internal static class NativeBehaviorDispatch
{
    // Ordinary behaviors always go to the shared stage consumer. Only behaviors
    // requiring access to an existing scene batch or a distinct render target
    // belong here. This is not a registry of supported component types.
    internal static bool NeedsSceneBinding(GimmickBehaviorDefinition behavior) => behavior.Type switch
    {
        "desktop" or "multiply-jacket" or "lane-starfield" => true, // captured surface, multiply or mask
        "masked-starfield" or "jacket-particles" => true,          // split particle passes
        "grid-sides" or "palette-slash" or "duration-slash" => true, // before-rails / pre-field
        "room-fx" or "reset-animation" => true,                   // room and previously emitted sprites
        "checker-tint" or "ambient-lifecycle" => true,             // simulation-only
        _ => false
    };

    public static bool AppendCommon(GimmickDefinition definition, GimmickBehaviorDefinition behavior,
        Func<string, double> mod, IReadOnlyList<NativeEffectEvent> events, double timeMs,
        List<NativeSpriteCommand> sprites, List<NativeRectCommand> rects, List<NativeTextCommand> texts, ref int order)
    {
        switch (behavior.Type)
        {
            case "lyric-sprite":
                EmitLyricSprite(PersistentSpriteTextState.SampleEvents(events, timeMs / 1000), sprites, ref order);
                return true;
            case "target-track":
                EmitTargetTrack(definition, mod, sprites, texts, ref order);
                return true;
            case "grid-sides":
                EmitGridSides(definition, behavior, mod, events, timeMs, true, sprites, rects, ref order);
                return true;
            case "room-fx":
                AddRect(rects, ref order, 0, 0, 320, 180, 0xffffff, mod("en_whiteoverlay"));
                return true;
            case "ambient-lifecycle": // Births are already scheduled by the simulation.
                return true;
            default:
                return false;
        }
    }
}
