using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Notes;
using KenomaGMK.Runtime.Skins;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Notes;

/// <summary>Logical frame plus optional partial/legacy atlas slot. The base frame
/// remains available to hosts that mix partial skins lazily.</summary>
public readonly record struct NoteArtFrame(NoteSkinFrame? Base, int PartialSlot, int LegacySlot);

public interface INoteArtSink
{
    void Sprite(NoteArtFrame frame, float x, float y, double alpha, float angle);
    void Strip(NoteArtFrame frame, float x, float y, float height, float uvTop, float uvHeight, double alpha);
    void Fill(Rect rect, Color color);
}

/// <summary>Shared skin lookup and draw order. Cache scoped skin keys at load time,
/// not in the per-note path. All input lanes are chart lanes, not replay button indices.</summary>
public sealed class NoteArtwork
{
    readonly NoteSkinProfile profile;
    readonly NoteSkinFrame?[] frames;
    const int Slots = 12;
    const int Head = 9, Body = 10, End = 11;

    public static bool IsPlayable(int type) => type is 0 or 1 or 2 or 6 or 7 or 8;

    public static int ReplayLane(int type, int lane, bool mirror)
    {
        bool wide = NoteGeometry.IsWideType(type);
        return NoteGeometry.LogicalLane(type, mirror ? (wide ? 2 : 3) - lane : lane);
    }

    public NoteArtwork(NoteSkinProfile profile)
    {
        this.profile = profile;
        frames = new NoteSkinFrame?[profile.SkinNames.Count * Slots * 4];
        for (int skin = 0; skin < profile.SkinNames.Count; skin++)
        for (int slot = 0; slot < Slots; slot++)
        for (int lane = 0; lane < 4; lane++)
            if (NoteGeometry.IsChartLane(slot, lane))
                frames[Index(skin, slot, lane)] = slot switch
                {
                    0 or 2 => profile.Chip(lane, skin),
                    1 => profile.Bumper(lane, skin),
                    6 => profile.ChipMine(lane, skin),
                    7 => profile.BumperMine(lane, skin),
                    8 => profile.JudgeBumper(lane, skin),
                    Head => profile.HoldHead(lane, skin),
                    Body => profile.HoldBody(lane, skin),
                    End => profile.HoldEnd(lane, skin),
                    _ => null
                };
    }

    static int Index(int skin, int slot, int lane) => (skin * Slots + slot) * 4 + lane;

    public NoteSkinFrame? SpanFrame(int type, int lane) =>
        IsPlayable(type) && NoteGeometry.IsChartLane(type, lane) ? frames[Index(0, type, lane)] : null;

    NoteArtFrame Frame(int slot, int lane, int skin, int partialSlot)
    {
        int legacy = skin == CustomScope.Legacy200Skin && partialSlot < 0
            ? Legacy200SkinLayout.Default.FrameIndex(slot >= Head ? 0 : slot, lane) : -1;
        return new(frames[Index(profile.Resolve(skin), slot, Math.Clamp(lane, 0, 3))], partialSlot, legacy);
    }

    public void Draw<T>(in NoteDrawCommand note, int skin, bool partial, bool direct,
        double legacyOverlay, float pixelScale, ref T sink) where T : INoteArtSink
    {
        if (note.Alpha <= 0 || !IsPlayable(note.Type)) return;
        int lane = note.Lane;
        float x = note.X;
        if (!note.IsHold)
        {
            if (note.Type == 2 || NoteGeometry.IsWideType(note.Type) && !NoteGeometry.IsChartLane(note.Type, lane)) return;
            int slot = PartialSkinBlendState.NoteSlot(partial, note.Type, lane);
            if (slot == -2) return;
            var anchor = NoteGeometry.SpriteAnchor(x, note.Y, note.Rotation, NoteGeometry.IsWideType(note.Type));
            sink.Sprite(Frame(note.Type, lane, skin, slot), anchor.X,
                NoteGeometry.ResolveSpriteY(anchor.Y, note.Rotation, pixelScale), note.Alpha, note.Rotation);
            return;
        }

        var hold = new HoldGeometry(note.Y, note.EndY, note.HoldPressed);
        bool blend = PartialSkinBlendState.OverridesHold(partial, lane);
        if (PartialSkinBlendState.UseLegacyBody(skin == CustomScope.Legacy200Skin, partial, direct, lane))
        {
            if (hold.ClipLegacyPlayfieldBody(lane, legacyOverlay, out float y, out float h, out var edge, out var fill))
            {
                sink.Fill(new(x - 11, y, 1, h), edge.Alpha(note.Alpha));
                sink.Fill(new(x - 10, y, 20, h), fill.Alpha(note.Alpha));
                sink.Fill(new(x + 10, y, 1, h), edge.Alpha(note.Alpha));
            }
        }
        else if (hold.ClipPlayfieldBody(out float top, out float height, out float relY, out float relH))
            sink.Strip(Frame(Body, lane, skin, blend ? 1 : -1), x, top, height, relY, relH, note.Alpha);
        if (hold.DrawHead) sink.Sprite(Frame(Head, lane, skin, blend ? 0 : -1), x, hold.Lower, note.Alpha, 0);
        sink.Sprite(Frame(End, lane, skin, blend ? 0 : -1), x, hold.Upper, note.Alpha, 0);
    }
}
