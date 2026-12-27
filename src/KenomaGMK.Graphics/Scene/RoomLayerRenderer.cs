#nullable enable

namespace KenomaGMK.Graphics.Scene;

/// <summary>Backend operations for a sampled room layer. Colours use GameMaker BGR.</summary>
public interface IRoomLayerSink
{
    void Fill(Rect rect, uint colorBgr, float alpha);
    void Filter(NativeShaderPass pass);
    void Sprite(NativeRoomLayerFrame layer, string sprite);

    /// <summary>Draw opaque-tinted tiles to a transparent surface and apply layer.Alpha
    /// once at composite. Return false if the pass cannot run, before painting the destination.</summary>
    bool IsolatedSprite(NativeRoomLayerFrame layer, string sprite, NativeShaderPass pass);
}

/// <summary>Shared dispatch for evaluated room content, independent of texture ownership.</summary>
public static class RoomLayerRenderer
{
    /// <summary>Dispatch one layer without boxing the host's draw context.</summary>
    public static void Draw<T>(NativeRoomLayerFrame? layer, ref T sink) where T : IRoomLayerSink
    {
        if (layer is not { Alpha: > 0 }) return;
        if (layer.FilterOnly)
        {
            if (layer.Effect is { } filter) sink.Filter(filter);
            return;
        }

        // No authored sprite means a room colour, not a failed texture lookup.
        if (layer.Sprite is not { Length: > 0 } sprite)
        {
            sink.Fill(new(0, 0, 320, 180), layer.ColorBgr, layer.Alpha);
            return;
        }

        if (layer.Effect is { } effect && sink.IsolatedSprite(layer, sprite, effect)) return;
        sink.Sprite(layer, sprite);
    }
}
