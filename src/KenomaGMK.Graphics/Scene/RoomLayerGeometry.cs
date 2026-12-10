using System.Collections.Generic;
using System.Numerics;

namespace KenomaGMK.Graphics.Scene;

/// <summary>Emit visible logical quads of a room sprite, independent of texture/atlas ownership.</summary>
public static class RoomLayerGeometry
{
    public static IEnumerable<Rect> Tiles(NativeRoomLayerFrame layer, int width, int height,
        Vector2 origin = default)
    {
        if (layer.Stretch) { width = 320; height = 180; origin = default; }
        if (width <= 0 || height <= 0) yield break;
        float Start(float offset, float pivot, int size, bool tile)
        {
            float p = offset - pivot;
            if (!tile) return p;
            float rem = p % size;
            return rem > 0 ? rem - size : rem;
        }
        float left = Start(layer.Offset.X, origin.X, width, layer.TileHorizontal);
        float top = Start(layer.Offset.Y, origin.Y, height, layer.TileVertical);
        if (!float.IsFinite(left) || !float.IsFinite(top)) yield break;
        for (int iy = 0; iy < (layer.TileVertical ? 180 / height + 2 : 1); iy++)
        {
            float y = top + iy * height;
            if (y >= 180) break;
            if (y + height <= 0) continue;
            for (int ix = 0; ix < (layer.TileHorizontal ? 320 / width + 2 : 1); ix++)
            {
                float x = left + ix * width;
                if (x >= 320) break;
                if (x + width > 0) yield return new(x, y, width, height);
            }
        }
    }
}
