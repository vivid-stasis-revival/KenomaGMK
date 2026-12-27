using System;
using System.Numerics;

namespace KenomaGMK.Graphics.Scene;

/// <summary>同一时刻的 VSP 图片轨道与 NoteMotion 坐标查询。Get 接收完整的属性名与图片标识。</summary>
public interface ICustomImageTracks
{
    /// <summary>读取已合成 MPF 写入与原生轨道后的标量值。</summary>
    double Get(string name);
    /// <summary>以宿主时间和谱面滚动距离求指定轨道的水平坐标。</summary>
    double NoteX(int lane, double distance);
    /// <summary>以宿主时间和谱面滚动距离求指定轨道的纵坐标。</summary>
    double NoteY(int lane, double distance);
}

/// <summary>320×180 逻辑空间中的图片姿态。矩阵按缩放、斜切、旋转、平移顺序组合。</summary>
public readonly record struct CustomImagePose(Matrix3x2 Matrix, int Frame, uint Rgb, double Alpha)
{
    /// <summary>在调用者提供的时间快照中求值。每张图片独立应用 CGMK 的 573613 时间哨兵；透明或无效投影返回 false。</summary>
    public static bool TryEvaluate<T>(string id, double width, double height, int frames, int lane, T tracks, out CustomImagePose pose)
        where T : struct, ICustomImageTracks
    {
        double Get(string property) => tracks.Get(property + "_" + id);
        pose = default;
        double alpha = Get("imgalp");
        if (alpha <= 0) return false;
        double xTime = Get("imgxtime"), yTime = Get("imgytime"), scaleTime = Get("imgscaleytime");
        double x = xTime == 573613 ? 0 : tracks.NoteX(lane, xTime);
        double y = yTime == 573613 ? 0 : tracks.NoteY(lane, yTime);
        double sy = scaleTime == 573613 ? 1 : (tracks.NoteY(lane, scaleTime) - tracks.NoteY(lane, 0)) / height;
        var matrix = Matrix3x2.CreateScale((float)(width * Get("imgscalex")), (float)(height * Get("imgscaley") * sy))
            * new Matrix3x2(1, (float)Get("imgskewy"), (float)Get("imgskewx"), 1, 0, 0)
            * Matrix3x2.CreateRotation((float)(Get("imgrot") * Math.PI / 180))
            * Matrix3x2.CreateTranslation((float)(Get("imgx") + Get("imgxb") + x), (float)(Get("imgy") + Get("imgyb") + y));
        if (!float.IsFinite(matrix.M11) || !float.IsFinite(matrix.M22) || !float.IsFinite(matrix.M31) || !float.IsFinite(matrix.M32))
            return false;
        int frame = (int)(Math.Max(0, Math.Round(Get("imgidx"), MidpointRounding.AwayFromZero)) % frames);
        pose = new(matrix, frame, (uint)Math.Clamp(Get("imgcolrgb"), 0, 16777215), alpha);
        return true;
    }
}

/// <summary>VSP routing uses the parser's effective draw priority, not the authored layer number.
/// Legacy particles draw mask images inline. Only a separate mask or application surface
/// uses the authored RGB factors for destination alpha as well.</summary>
public readonly record struct CustomImagePass(LayerRange Range, bool SeparateMask, bool Mask, bool Application)
{
    public bool Includes(double drawPriority, bool isMask) =>
        (isMask && SeparateMask) == Mask && Range.Includes(drawPriority);

    public (ImageQuad Quad, Rect Uv, SurfaceBlend Blend) Resolve(Matrix3x2 matrix, int frame, int frames, SurfaceBlend blend)
    {
        if (frames <= 0 || (uint)frame >= (uint)frames) throw new ArgumentOutOfRangeException(nameof(frame));
        return (ImageQuad.Transform(matrix), new(frame / (float)frames, 0, 1f / frames, 1),
            blend with { MatchAlpha = Mask || Application });
    }
}
