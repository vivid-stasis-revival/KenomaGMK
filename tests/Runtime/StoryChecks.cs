// 验证剧情窗口、文字效果、反向取样与音频混合。

using System.Text;
using KenomaGMK.Runtime.Sequence;
using KenomaGMK.Runtime.Effects;

internal static class StoryChecks
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
    public static void Run()
    {
        var sequence = new StorySequence();
        sequence.Windows.Add(new("begin", 10, 12, 13, 132, 1));
        sequence.Cues.Add(new(10.5, "begin", "DO_ST", "Hello, {0}.", FormatPlayerName: true));
        sequence.Cues.Add(new(11, "begin", "Dawn", "A`e{jitter}BC`e{normal}D"));
        float Width(string text) => text.Length * 5;
        Check(NativeStoryState.Sample(sequence, 10, _ => false, Width) == null, "Untriggered story window became visible");
        var blank = NativeStoryState.Sample(sequence, 10.25, _ => true, Width)!;
        Check(blank.Lines.Count == 0 && blank.Y < 180 && blank.Y > 132, "Source textbox must enter before its first text cue");
        var missing = NativeStoryState.Sample(sequence, 10.8, _ => true, Width)!;
        Check(missing.Speaker == "" && missing.Lines.Count == 0, "Unknown source-save context must not show tokens");
        var context = new NativeStoryContext("Aya", 27, "Sacrificial");
        var named = NativeStoryState.Sample(sequence, 10.9, _ => true, Width, context)!;
        Check(named.Lines.SequenceEqual(new[] { "Hello, Aya." }), "Player name interpolation changed literal dialogue");
        Check(named.Speaker == Convert.ToBase64String(Encoding.UTF8.GetBytes("FIND ME IN THE VOID")) && named.SpeakerLeftAligned,
            "Source title branch did not resolve the Base64 name");
        Check(NativeStoryState.ResolveSpeaker("DO_ST", new("Aya", 27, ""), 1) == Convert.ToBase64String(Encoding.UTF8.GetBytes("THE TITLE BETRAYS YOU")),
            "Non-Sacrificial source name branch changed");
        var jitter = NativeStoryState.Sample(sequence, 11.5, _ => true, Width, context)!;
        Check(jitter.Lines.SequenceEqual(new[] { "ABCD" }) && jitter.JitterCharacters!.SetEquals(new[] { 1, 2 }), "Inline effects were shown literally or applied to the wrong characters");
        Check(NativeStoryState.Sample(sequence, 12, _ => true, Width, context)!.Cleared, "Source clear time changed");
        Check(NativeStoryState.Sample(sequence, 13, _ => true, Width, context) == null, "Destroyed source textbox persisted");
        var reverse = NativeStoryState.Sample(sequence, 10.9, _ => true, Width, context)!;
        Check(reverse.Lines.SequenceEqual(named.Lines) && reverse.Speaker == named.Speaker, "Reverse seek changed source story state");

        // 已禁用的层不能读取轨道；前景范围与严格门限分别对应两端已验证的渲染入口。
        Check(CommonPostOrder.ResolvePosterize(false, true, 1) == CommonPostOrder.PosterizePass.AtRoomDepth, "6222 native room depth");
        Check(CommonPostOrder.ResolvePosterize(true, true, 1) == CommonPostOrder.PosterizePass.AtRoomDepth, "CGMK 1.15 room FX precede Draw_74");
        Check(CommonPostOrder.ResolvePosterize(true, false, 1) == CommonPostOrder.PosterizePass.None, "hidden profile blocks fallback");
        Check(CommonPostOrder.ResolvePosterize(true, null, 1) == CommonPostOrder.PosterizePass.AfterShaderFallback, "unprofiled fallback");
        Check(!RoomVisibility.Active("FX_red", false, true, -1, "fx_red", false, true, true, true,
            _ => throw new Exception("禁用层不应查询轨道")), "禁用层");
        Check(RoomVisibility.Enabled(Math.BitDecrement(.5)) && !RoomVisibility.Enabled(Math.BitDecrement(.5), tolerance: 0), "门限舍入");
        Check(RoomVisibility.Active("FX_red", true, true, -1, null, false, true, false, true, _ => 0), "显式关闭原生颜色控制");
        Check(!RoomVisibility.Active("FX_red", true, true, -1, null, true, false, true, true, _ => 1), "Custom 非基础 FX");
        Console.WriteLine("PASS 剧情窗口、清屏、逐字特效与回退");
    }

    sealed class StorySequence : IStorySequence
    {
        public List<StoryWindow> Windows { get; } = [];
        public List<StoryCue> Cues { get; } = [];
        public IReadOnlyList<StoryWindow> StoryWindows => Windows;
        public IReadOnlyList<StoryCue> Story => Cues;
    }
}
