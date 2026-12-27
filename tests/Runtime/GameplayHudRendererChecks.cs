using KenomaGMK.Runtime.Behaviors;

internal static class GameplayHudRendererChecks
{
    // Observe the actual ordered draw stream, not just the underlying layout helpers.
    readonly record struct Draw(string Name, float X = 0, float Y = 0, int Frame = 0, double Alpha = 1);

    sealed class Sink : IGameplayHudSink
    {
        readonly List<Draw> calls = [];

        public void Sprite(string name, int frame, float x, float y, double alpha, float scale, uint rgb) =>
            calls.Add(new(name, x, y, frame, alpha));
        public void Text(string text, float x, float y, uint rgb, double alpha, bool centered, bool credits) =>
            calls.Add(new(credits ? "credits:" + text : text, x, y, Alpha: alpha));
        public void Graph(int y) => calls.Add(new("graph", Y: y));
        public void Digit(int frame, float x, float y) => calls.Add(new("digit", x, y, frame));
        public void LegacyDigits(string text, float x, float y) => calls.Add(new("legacy:" + text, x, y));
        public void Overlay(bool footer, double alpha) => calls.Add(new(footer ? "footer" : "proxy", Alpha: alpha));
        public void Title(float x, float y, double alpha) => calls.Add(new("title", x, y, Alpha: alpha));
        public void CustomBadge(float x, float y, double alpha) => calls.Add(new("badge", x, y, Alpha: alpha));

        public void Expect(string scenario, params Draw[] expected)
        {
            if (!calls.SequenceEqual(expected))
                throw new InvalidOperationException($"HUD {scenario}: expected {string.Join(", ", expected.AsEnumerable())}; got {string.Join(", ", calls)}");
            calls.Clear();
        }
    }

    internal static void Run()
    {
        var sink = new Sink();
        GameplayHudRenderer.Proxy(null, 102.5, 1, ref sink);
        sink.Expect("EX only / ties to even", new("proxy"), new("sp_2024cc_score", 259, 18, 2),
            new("102", 295, 19), new("Escape", 38, 4));
        GameplayHudRenderer.Proxy(103.5, null, .5, ref sink);
        sink.Expect("score only / credits font", new("proxy", Alpha: .5), new("sp_2024cc_score", 259, 2, 0, .5),
            new("credits:104", 290, 1, Alpha: .5), new("Escape", 38, 4, Alpha: .5));
        GameplayHudRenderer.Fixed(1, 0, 20, 0, ref sink);
        sink.Expect("hidden footer");
        GameplayHudRenderer.Fixed(1, 0, -1, .5, ref sink);
        sink.Expect("custom badge", new("footer", Alpha: .5), new("title", 3, 168, Alpha: .5),
            new("badge", 274, 167, Alpha: .5));

        int[][] bounds = new int[100][];
        Array.Fill(bounds, new[] { 0, 0, 11, 9 });
        var feedback = new HudFeedback("", 0, 0, 0, 2, 1, true, false, true,
            new("2", "CYCLE COUNT", true), TextY: 150, OutlineCorners: false, CenterAdvance: true);
        if (GameplayHudRenderer.Feedback(feedback, bounds, ref sink))
            throw new InvalidOperationException("CYCLE COUNT must suppress spectator timing and particles");
        sink.Expect("counter replaces combo", new("digit", 154.5f, 14, 18), new("CYCLE COUNT", 160, 26));

        feedback = feedback with { Counter = null };
        GameplayHudRenderer.Feedback(feedback with { HitAge = 3 }, bounds, ref sink);
        sink.Expect("expired text keeps judgment sprite", new Draw("sp_judgements_2", 160, 24, 1));
        GameplayHudRenderer.Feedback(feedback with { SpriteMode = 3, HitAge = 2.125 }, bounds, ref sink);
        const string label = "A.CRITICAL 2";
        sink.Expect("graph before fading four-sided text", new("graph", Y: 24),
            new(label, 159, 150, Alpha: .25), new(label, 161, 150, Alpha: .25),
            new(label, 160, 149, Alpha: .25), new(label, 160, 151, Alpha: .25),
            new(label, 160, 150, Alpha: .25));
        GameplayHudRenderer.Feedback(feedback with { TopText = "2", LegacyDigits = true, ComboAge = double.PositiveInfinity, HitAge = double.PositiveInfinity },
            null, ref sink);
        sink.Expect("legacy digits before first hit", new Draw("legacy:2", 160, 1));
        Console.WriteLine("PASS GameplayHudRenderer: proxy, fixed, counter, graph, fade and legacy commands");
    }
}
