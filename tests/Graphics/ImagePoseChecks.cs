using System;
using System.IO;
using System.Numerics;
using KenomaGMK.Graphics.Scene;

/// <summary>在相邻图片间交替使用时间属性，检查哨兵、矩阵顺序与图集帧索引。</summary>
internal static class ImagePoseChecks
{
    readonly record struct Tracks(bool UseTime, bool Transparent) : ICustomImageTracks
    {
        public double Get(string key) => key switch
        {
            "imgalp_id" => Transparent ? 0 : .25,
            "imgidx_id" => 3.5,
            "imgxtime_id" or "imgytime_id" or "imgscaleytime_id" => UseTime ? 2 : 573613,
            "imgscalex_id" or "imgscaley_id" => 1,
            "imgrot_id" => 90,
            "imgx_id" => 3,
            "imgyb_id" => 4,
            "imgcolrgb_id" => 16777216,
            _ => 0
        };
        public double NoteX(int lane, double distance) => lane * distance;
        public double NoteY(int lane, double distance) => lane + distance;
    }

    internal static void Run()
    {
        foreach (bool motion in new[] { true, false })
        {
            if (!CustomImagePose.TryEvaluate("id", 2, 4, 3, 3, new Tracks(motion, false), out var pose))
                throw new InvalidDataException("可见图片被丢弃。");
            Vector2 topLeft = new(3 + (motion ? 6 : 0), 4 + (motion ? 5 : 0));
            if (pose.Frame != 1 || pose.Alpha != .25 || pose.Rgb != 16777215 ||
                Vector2.Distance(Vector2.Transform(Vector2.One, pose.Matrix), topLeft + new Vector2(motion ? -2 : -4, 2)) > .0001)
                throw new InvalidDataException("VSP 姿态或帧选择错误。");
        }
        if (CustomImagePose.TryEvaluate("id", 2, 4, 3, 3, new Tracks(false, true), out _))
            throw new InvalidDataException("透明图片未剔除。");
        var ordinary = new CustomImagePass(new(-799, -702), true, false, false);
        var mask = ordinary with { Mask = true };
        var legacy = ordinary with { SeparateMask = false };
        if (!mask.Includes(-799, true) || mask.Includes(-702, true) || mask.Includes(-799, false) ||
            ordinary.Includes(-799, true) || !legacy.Includes(-799, true))
            throw new InvalidDataException("VSP mask routing and half-open priority");
        var subtract = KenomaGMK.Graphics.SurfaceBlend.FromVsp("subtract");
        var draw = mask.Resolve(Matrix3x2.Identity, 2, 4, subtract);
        if (draw.Uv != new KenomaGMK.Graphics.Rect(.5f,0,.25f,1) || draw.Blend != subtract ||
            ordinary.Resolve(Matrix3x2.Identity,0,1,subtract).Blend.MatchAlpha ||
            !(ordinary with { Application = true }).Resolve(Matrix3x2.Identity,0,1,subtract).Blend.MatchAlpha)
            throw new InvalidDataException("VSP atlas UV or blend alpha");
        Console.WriteLine("PASS VSP image poses, range, mask, UV and blend");
    }
}
