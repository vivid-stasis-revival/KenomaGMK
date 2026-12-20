using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>cc.Create instantiates these Draw_0 helpers independently of the VSB object.</summary>
public enum NativeChartCaption { None, Designer, Samples }

public static class NativeChartCaptions
{
    public static NativeChartCaption Resolve(string? songName, string? songRoot)
    {
        // A bare disc VSB has no info.json. Never let the folder override an explicit title.
        if (!string.IsNullOrWhiteSpace(songName))
            return songName switch
            {
                "safe_state (MANIAQ Sound Team Remix)" => NativeChartCaption.Designer,
                "DeSPAROLA" => NativeChartCaption.Samples,
                _ => NativeChartCaption.None
            };
        string? key = songRoot == null ? null : Path.GetFileName(Path.TrimEndingDirectorySeparator(songRoot));
        return key?.ToLowerInvariant() switch
        {
            "safestate" => NativeChartCaption.Designer,
            "desparola" => NativeChartCaption.Samples,
            _ => NativeChartCaption.None
        };
    }

    // Each source interval is (start, nextStart], including the deliberately blank sample.
    static readonly (double Start, string Text)[] headings =
    [
        (.1, "Cu"), (.536, "Curr"), (1.071, "Current"), (1.339, "Current Sa"),
        (1.607, "Current Samp"), (1.875, "Current Samples")
    ];
    static readonly (double Start, string Text)[] samples =
    [
        (2.143, "Darklove"), (19.286, "Darklove / execution_program"),
        (27.857, "execution_program / Orphen"), (36.429, "execution_program / Orphen / STARGAZERS"),
        (45, "Revelation / Orphen"), (62.143, "Darklove / PYROMANIA"),
        (68.571, "PYROMANIA / ASTELLION"), (70.714, "ASTELLION / Angel's Window"),
        (87.857, "execution_program"), (96.429, "execution_program / Orphen"),
        (105, "Orphen"), (109.286, "Orphen / Revelation"), (126.429, "PYROMANIA"),
        (128.571, "PYROMANIA / Angel's Window"), (145.714, "PYROMANIA / Angel's Window / execution_program"),
        (150, "Angel's Window / execution_program"), (167.143, "execution_program / PYROMANIA / ASTELLION"),
        (184.286, "execution_program / PYROMANIA"), (186.429, ""), (192.857, "Last Wish")
    ];

    static string Lookup((double Start, string Text)[] cues, double seconds)
    {
        for (int i = cues.Length - 1; i >= 0; --i)
            if (seconds > cues[i].Start) return cues[i].Text;
        return "";
    }

    public static (NativeTextCommand Header, NativeTextCommand Body)? At(NativeChartCaption caption, double seconds)
    {
        const string stage = GimmickStages.BeforePost;
        if (caption == NativeChartCaption.Designer && seconds > 0)
        {
            (string name, uint color) = seconds switch
            {
                <= 40.5 => ("Timid", 16776960u),
                <= 64.5 => ("Tari", 255u),
                <= 88.5 => ("Stelli", 16711879u),
                <= 112.5 => ("Kerza", 27391u),
                <= 124.5 => ("Lumbud", 16711879u),
                <= 136.5 => ("Lumbud / Stelli", 16711879u),
                _ => ("AriaL", 16711680u)
            };
            float alpha = (float)Math.Min(seconds, 1);
            return (new("Chart Designer:", 5, 49, "default", 1, 0xffffff, alpha, 0, stage),
                new(name, 5, 59, "default", 1, color, alpha, 0, stage));
        }
        if (caption == NativeChartCaption.Samples && seconds is > .1 and <= 999)
            return (new(Lookup(headings, seconds), 5, 19, "default", 1, 0xffffff, 1, 0, stage),
                new(Lookup(samples, seconds), 5, 30, "default", 1, 0xff69be, 1, 0, stage)
                { WordWrap = true, WrapWidth = 100, LineHeight = 10 });
        return null;
    }
}
