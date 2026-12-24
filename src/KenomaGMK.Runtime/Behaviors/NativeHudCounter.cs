using System.Globalization;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>o_combodisplay 的临时读数。只替换 HUD，不修改连击、判定或分数。</summary>
public readonly record struct NativeHudCounter(string Text, string Label, bool HideJudgement)
{
    // o_judgement_ingame.Step_0 resets y from ystart every step. Only
    // df_countdown adds 10; the combo's independent bounce never moves it.
    public int JudgementOffset => HideJudgement ? 0 : 10;

    public static NativeHudCounter? At(GimmickTimeline timeline, double time) =>
        AtCore(timeline.Native?.Data, timeline.Native?.ResourceRoom, timeline, time, null);

    public static NativeHudCounter? At(GimmickDefinition? definition, string? room, Func<string, double> readMod) =>
        AtCore(definition, room, null, 0, readMod);

    static NativeHudCounter? AtCore(
        GimmickDefinition? definition,
        string? room,
        GimmickTimeline? timeline,
        double time,
        Func<string, double>? readMod)
    {
        // 6222 checks the unrounded value before replacing combo_text (Other_12).
        if (room == "scene_gameplay_stopmotion" && definition?.Behavior("crt-console") is { } console)
        {
            string modName = console.Mod("sm_cyclecount");
            double count = timeline != null ? timeline.Get(modName, time) : readMod!(modName);
            if (count != 0)
                return new(Math.Round(count).ToString("0", CultureInfo.InvariantCulture), "CYCLE COUNT", true);
        }

        double countdown = timeline != null ? timeline.Get("df_countdown", time) : readMod!("df_countdown");
        return countdown > 0
            ? new(countdown.ToString("0.00", CultureInfo.InvariantCulture).PadLeft(5), "COUNTDOWN", false)
            : null;
    }
}
