using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;

internal static class RoomLayerChecks
{
    struct Sink : IRoomLayerSink
    {
        public string? Calls;
        public bool CanFilter;
        public void Fill(Rect rect, uint colorBgr, float alpha)
        {
            Check(rect == new Rect(0, 0, 320, 180) && colorBgr == 0x1234ab && alpha == .75f, "logical rectangle/tint");
            Calls += "C";
        }
        public void Filter(NativeShaderPass pass) => Calls += "F";
        public void Sprite(NativeRoomLayerFrame layer, string sprite) => Calls += "S";
        public bool IsolatedSprite(NativeRoomLayerFrame layer, string sprite, NativeShaderPass pass)
        {
            Calls += "I";
            return CanFilter;
        }
    }

    static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Room layer: " + message);
    }

    public static void Run()
    {
        var overlay = new GimmickRoomLayer
        {
            Name = "whiteoverlay_bg", Depth = 426, Visible = false, VisibleMod = "en_whiteoverlay",
            Alpha = .75, ColorBgr = 0x1234ab
        };
        var drawings = new GimmickRoomLayer { Depth = 355, Drawings = [new()] };
        var peer = new GimmickRoomLayer { Depth = 426, Sprite = "peer" };
        var definition = new GimmickDefinition { RoomLayers = [drawings, overlay, peer, new() { Depth = 1000 }] };
        Check(GimmickStageEmitter.RoomLayersInRange(definition, 355, 426).SequenceEqual([overlay, peer]),
            "depth boundaries and stable ties");
        Check(GimmickStageEmitter.RoomLayersInRange(definition, 354, 426).SequenceEqual([overlay, peer, drawings]),
            "descending depth");

        Check(GimmickStageEmitter.StageForRoomDepth(497,497)==GimmickStages.AfterRails &&
              GimmickStageEmitter.StageForRoomDepth(426,497)==GimmickStages.AfterRails &&
              GimmickStageEmitter.StageForRoomDepth(498,497)==GimmickStages.Background &&
              GimmickStageEmitter.StageForRoomDepth(426,null)==GimmickStages.BeforeRails,
              "sampled and direct room boundaries");

        var frames = new List<NativeRoomLayerFrame>();
        var sink = new Sink();
        void Sample(double visibility)
        {
            frames.Clear();
            GimmickStageEmitter.AppendRoomLayers(definition, [], 263210,
                name => name == "en_whiteoverlay" ? visibility : 0, _ => 0, _ => 0, frames);
            Check(!frames.Any(f => f.Depth == 355 && f.Sprite == null), "drawing container has no implicit fill");
            RoomLayerRenderer.Draw(frames.Single(f => f.Name == "whiteoverlay_bg"), ref sink);
        }
        Sample(0);
        Check(sink.Calls == null, "hidden layer");
        Sample(1);
        Check(sink.Calls == "C", "visible colour layer");
        drawings.Sprite = "over_drawings";
        Sample(0);
        Check(frames.Any(f => f.Sprite == "over_drawings"), "drawings do not suppress an authored sprite");
        var image = frames.Single(f => f.Sprite == "peer");
        var pass = new NativeShaderPass("test", new Dictionary<string,double[]>(), new Dictionary<string,string>(), [], []);
        RoomLayerRenderer.Draw(null, ref sink);
        RoomLayerRenderer.Draw(image with { FilterOnly = true, Sprite = null }, ref sink);
        RoomLayerRenderer.Draw(image with { Alpha = 0, FilterOnly = true, Effect = pass }, ref sink);
        Check(sink.Calls == "C", "null, empty filter and hidden filter are no-ops");
        RoomLayerRenderer.Draw(image with { FilterOnly = true, Sprite = null, Effect = pass }, ref sink);
        RoomLayerRenderer.Draw(image, ref sink);
        RoomLayerRenderer.Draw(image with { Effect = pass }, ref sink);
        sink.CanFilter = true;
        RoomLayerRenderer.Draw(image with { Effect = pass }, ref sink);
        Check(sink.Calls == "CFSISI", "screen filter, sprite, unsupported and successful isolated pass");
        Console.WriteLine("PASS RoomLayerChecks: visibility, fill, drawing containers, depth and filter fallback");
    }
}
