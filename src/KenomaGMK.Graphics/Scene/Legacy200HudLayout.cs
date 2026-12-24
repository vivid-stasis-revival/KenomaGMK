#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace KenomaGMK.Graphics.Scene;

/// <summary>32×32 虚拟字形画布内的像素裁切矩形。</summary>
public readonly record struct Legacy200GlyphBounds(int X, int Y, int Width, int Height);

/// <summary>虚拟字形裁切框与已修剪 TPAG 帧求交后的源子矩形与目标偏移。</summary>
public readonly record struct Legacy200TrimmedGlyphMap(
    int SourceX,
    int SourceY,
    int SourceWidth,
    int SourceHeight,
    int OffsetX,
    int OffsetY,
    int DrawWidth,
    int DrawHeight,
    Rect NormalizedUv)
{
    public Rect DestinationRect(float penX, float textY, int virtualBoxY) =>
        new(penX + OffsetX, textY - 1f + virtualBoxY + OffsetY, DrawWidth, DrawHeight);
}

/// <summary>单枚已排版的 Legacy 2.0.0 精灵字形绘制描述。</summary>
public readonly record struct Legacy200GlyphPlacement(
    char Character,
    int FrameIndex,
    float PenX,
    float DrawY,
    Legacy200GlyphBounds VirtualBounds);

/// <summary>带 24 位 RGB 颜色（0xRRGGBB）的纯色矩形。</summary>
public readonly record struct Legacy200ColoredRect(Rect Bounds, uint Rgb);

/// <summary>带上下 24 位 RGB 颜色（0xRRGGBB）的垂直渐变矩形。</summary>
public readonly record struct Legacy200VerticalGradientRect(Rect Bounds, uint TopRgb, uint BottomRgb);

/// <summary>Legacy 2.0.0 ProxyHud 顶层外壳、暂停框、赛道边框与右上角计分框的完整几何描述。</summary>
public readonly record struct Legacy200ProxyShellGeometry(
    int PlayfieldWidth,
    int LeftBorderX,
    int RightBorderX,
    Rect OverlayClipRect,
    Rect OverlayQuadRect,
    Rect PauseOuterBlackRect,
    Rect PauseInnerWhiteRect,
    float PauseLabelX,
    float PauseLabelY,
    float CancelLabelX,
    float CancelLabelY,
    Rect ScoreboardBlackRect,
    Rect ScoreboardTopPinkRect,
    Rect ScoreboardUpperLeftPinkRect,
    Legacy200VerticalGradientRect ScoreboardLeftGradient,
    Rect ScoreboardLowerLeftCyanRect,
    Rect ScoreboardBottomCyanRect,
    float CourseOverlayX,
    float CourseOverlayY);

/// <summary>Legacy 2.0.0 精灵数字锚点（中心 X、基准 Y、字距）。</summary>
public readonly record struct Legacy200SpriteTextAnchor(string Sprite, float CenterX, float TextY, int Spacing);

/// <summary>
/// CGM <c>cgm_legacy200_hud.gml</c> 与 2.0.0 HUD 呈现的共享纯数据/几何布局：
/// 涵盖两套完整 95 项 32×32 字形裁切表、TPAG 修剪交集映射、居中排版、
/// 可变赛道宽度（<c>playfieldWidth</c>）的顶栏/边框/计分板/底栏/阶梯难度签几何、
/// 确定性 60 Hz <c>17+++</c> 跳变、连击与 <c>string_format(3, 2)</c> 准确率格式化及样式 1 判定精灵替换规则。
/// </summary>
public static class Legacy200HudLayout
{
    public const int FirstChar = 32;
    public const int GlyphCount = 95;
    public const int VirtualGlyphSize = 32;

    public const float CanvasWidth = 320f;
    public const float CanvasHeight = 180f;
    public const float GameplayFooterY = 165f;
    public const int DefaultPlayfieldWidth = 92;

    public const string OverlaySprite = "sp_gameplayoverlay";
    public const string CourseOverlaySprite = "sp_lg_coursescore_overlay";
    public const string ComboFontSprite = "sp_lg_combofont";
    public const string AccScoreFontSprite = "sp_scorefont_acc_new";
    public const string ExScoreFontSprite = "sp_scorefont_ex_new";
    public const string CourseScoreFontSprite = "sp_scorefont_course_new";
    public const string ClassicJudgementSprite = "sp_judgements";
    public const string ModernJudgementSprite = "sp_judgements_2";

    public const uint ScoreboardPinkRgb = 0xFF006Eu;
    public const uint ScoreboardCyanRgb = 0x00FFFFu;
    public const uint AccuracyFallbackTintRgb = 0xFFBFE9u;
    public const uint ExFallbackTintRgb = 0xABDFFFu;

    public const uint OpeningColorRgb = 0x00FF21u;
    public const uint MiddleColorRgb = 0x0094FFu;
    public const uint FinaleColorRgb = 0xFF0000u;
    public const uint EncoreColorRgb = 0xB200FFu;
    public const uint ShatterColorRgb = 0x808080u;
    public const uint BackstageColorRgb = 0xFF006Eu;
    public const uint CustomDifficultyColorRgb = 0xFFFFFFu;

    public static readonly Legacy200SpriteTextAnchor AccuracyScoreAnchor = new(AccScoreFontSprite, 284f, -3f, -2);
    public static readonly Legacy200SpriteTextAnchor ExScoreAnchor = new(ExScoreFontSprite, 284f, 13f, -2);
    public static readonly Legacy200SpriteTextAnchor CourseScoreAnchor = new(CourseScoreFontSprite, 32f, 29f, -2);

    public static readonly Rect FixedFooterRect = new(0f, GameplayFooterY, CanvasWidth, CanvasHeight - GameplayFooterY);
    public const float CaptionX = 3f;
    public const float CaptionY = 168f;
    public const float ComboCenterX = 160f;
    public const float ComboBaseTextY = 1f;
    public const int ComboSpacing = 0;

    static readonly Legacy200GlyphBounds[] scoreBounds =
    [
        new(13, 16, 2, 1), new(0, 0, 0, 0), new(13, 13, 2, 1), new(13, 15, 3, 1), new(13, 13, 3, 4),
        new(13, 13, 4, 5), new(13, 13, 3, 4), new(13, 13, 1, 1), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(14, 14, 1, 1), new(14, 14, 1, 2), new(13, 16, 1, 1), new(0, 0, 0, 0), new(14, 16, 1, 2),
        new(13, 13, 2, 4), new(12, 10, 9, 11), new(13, 10, 7, 11), new(12, 10, 9, 11), new(12, 10, 9, 11),
        new(12, 10, 9, 11), new(12, 10, 9, 11), new(12, 10, 9, 11), new(12, 10, 9, 11), new(12, 10, 9, 11),
        new(12, 10, 9, 11), new(13, 14, 1, 3), new(0, 0, 0, 0), new(0, 0, 0, 0), new(13, 14, 2, 2),
        new(0, 0, 0, 0), new(14, 14, 1, 1), new(13, 14, 1, 2), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 1, 4), new(13, 13, 2, 4), new(14, 13, 1, 4), new(13, 13, 1, 4), new(13, 13, 2, 4),
        new(13, 13, 3, 4), new(13, 13, 1, 4), new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 1), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 3, 3), new(13, 13, 1, 4), new(13, 13, 3, 4), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 2, 4), new(13, 13, 2, 4), new(0, 0, 0, 0), new(13, 16, 2, 1), new(13, 13, 1, 1),
        new(13, 14, 2, 3), new(13, 13, 2, 4), new(13, 14, 2, 3), new(13, 14, 2, 3), new(13, 14, 2, 3),
        new(13, 13, 2, 4), new(13, 14, 2, 2), new(13, 13, 2, 4), new(13, 13, 1, 4), new(0, 0, 0, 0),
        new(13, 13, 1, 4), new(13, 13, 1, 4), new(13, 14, 3, 3), new(13, 14, 2, 3), new(13, 14, 2, 3),
        new(13, 14, 2, 3), new(13, 14, 2, 2), new(13, 14, 2, 3), new(13, 14, 2, 3), new(13, 13, 2, 4),
        new(13, 14, 2, 3), new(13, 14, 2, 3), new(13, 14, 3, 2), new(13, 14, 2, 3), new(13, 14, 1, 2),
        new(13, 14, 2, 3), new(13, 13, 2, 4), new(13, 13, 1, 4), new(15, 13, 2, 4), new(13, 14, 3, 1)
    ];

    static readonly Legacy200GlyphBounds[] comboBounds =
    [
        new(13, 16, 2, 1), new(0, 0, 0, 0), new(13, 13, 2, 1), new(13, 15, 3, 1), new(13, 13, 3, 4),
        new(11, 10, 12, 11), new(13, 13, 3, 4), new(13, 13, 1, 1), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(14, 14, 1, 1), new(14, 14, 1, 2), new(13, 16, 1, 1), new(13, 13, 7, 5), new(14, 16, 1, 2),
        new(13, 13, 2, 4), new(12, 10, 9, 11), new(13, 10, 7, 11), new(12, 10, 9, 11), new(12, 10, 9, 11),
        new(12, 10, 9, 11), new(12, 10, 9, 11), new(12, 10, 9, 11), new(12, 10, 9, 11), new(12, 10, 9, 11),
        new(12, 10, 9, 11), new(13, 14, 1, 3), new(0, 0, 0, 0), new(0, 0, 0, 0), new(13, 14, 2, 2),
        new(0, 0, 0, 0), new(14, 14, 1, 1), new(13, 14, 1, 2), new(12, 10, 9, 11), new(13, 13, 2, 4),
        new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 1, 4), new(13, 13, 2, 4), new(14, 13, 1, 4), new(13, 13, 1, 4), new(13, 13, 2, 4),
        new(12, 10, 9, 11), new(13, 13, 1, 4), new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 2, 4), new(13, 13, 2, 4), new(13, 13, 2, 1), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 3, 3), new(12, 10, 9, 11), new(13, 13, 3, 4), new(13, 13, 2, 4), new(13, 13, 2, 4),
        new(13, 13, 2, 4), new(13, 13, 2, 4), new(0, 0, 0, 0), new(13, 16, 2, 1), new(13, 13, 1, 1),
        new(13, 14, 2, 3), new(13, 13, 2, 4), new(13, 14, 2, 3), new(13, 14, 2, 3), new(13, 14, 2, 3),
        new(13, 13, 2, 4), new(13, 14, 2, 2), new(13, 13, 2, 4), new(13, 13, 1, 4), new(0, 0, 0, 0),
        new(13, 13, 1, 4), new(13, 13, 1, 4), new(13, 14, 3, 3), new(13, 14, 2, 3), new(13, 14, 2, 3),
        new(13, 14, 2, 3), new(13, 14, 2, 2), new(13, 14, 2, 3), new(13, 14, 2, 3), new(13, 13, 2, 4),
        new(13, 14, 2, 3), new(13, 14, 2, 3), new(13, 14, 3, 2), new(13, 14, 2, 3), new(13, 14, 1, 2),
        new(13, 14, 2, 3), new(13, 13, 2, 4), new(13, 13, 1, 4), new(15, 13, 2, 4), new(13, 14, 3, 1)
    ];

    public static IReadOnlyList<Legacy200GlyphBounds> ScoreBounds { get; } = Array.AsReadOnly(scoreBounds);
    public static IReadOnlyList<Legacy200GlyphBounds> ComboBounds { get; } = Array.AsReadOnly(comboBounds);
    public static ReadOnlySpan<Legacy200GlyphBounds> ScoreBoundsSpan => scoreBounds;
    public static ReadOnlySpan<Legacy200GlyphBounds> ComboBoundsSpan => comboBounds;

    /// <summary>按精灵名称选取对应的 95 项字形裁切表（<c>sp_lg_combofont</c> 用 ComboBounds，计分精灵用 ScoreBounds）。</summary>
    public static ReadOnlySpan<Legacy200GlyphBounds> BoundsForSprite(string sprite) =>
        string.Equals(sprite, ComboFontSprite, StringComparison.Ordinal) ? comboBounds : scoreBounds;

    /// <summary>查询单字符在指定精灵字体中的帧号（0..94）与虚拟 32×32 裁切框。</summary>
    public static bool TryGetGlyphBounds(string sprite, char character, out int frameIndex, out Legacy200GlyphBounds bounds)
    {
        int index = character - FirstChar;
        var table = BoundsForSprite(sprite);
        if ((uint)index >= (uint)table.Length)
        {
            frameIndex = -1;
            bounds = default;
            return false;
        }
        frameIndex = index;
        bounds = table[index];
        return true;
    }

    /// <summary>当缺失原版 <c>sp_scorefont_*_new</c> 回退到 <c>sp_lg_combofont</c> 时的规范着色（RGB）。</summary>
    public static uint FallbackTintRgb(string requestedSprite) => requestedSprite switch
    {
        AccScoreFontSprite => AccuracyFallbackTintRgb,
        ExScoreFontSprite => ExFallbackTintRgb,
        _ => 0xFFFFFFu
    };

    /// <summary>
    /// 将 32×32 虚拟字形裁切框 <paramref name="virtualBox"/> 与精灵帧的 TPAG 修剪框
    /// (<paramref name="targetX"/>, <paramref name="targetY"/>, <paramref name="targetW"/>, <paramref name="targetH"/>)
    /// 求交，返回已修剪帧内部的源子矩形与目标绘制偏移，杜绝二次裁切。
    /// 未修剪的 32×32 源帧传入 (0, 0, 32, 32)。
    /// </summary>
    public static bool TryMapTrimmedGlyph(
        Legacy200GlyphBounds virtualBox,
        int targetX,
        int targetY,
        int targetW,
        int targetH,
        out Legacy200TrimmedGlyphMap mapped)
    {
        if (virtualBox.Width <= 0 || virtualBox.Height <= 0 || targetW <= 0 || targetH <= 0)
        {
            mapped = default;
            return false;
        }

        int x0 = Math.Max(virtualBox.X, targetX);
        int y0 = Math.Max(virtualBox.Y, targetY);
        int x1 = Math.Min(virtualBox.X + virtualBox.Width, targetX + targetW);
        int y1 = Math.Min(virtualBox.Y + virtualBox.Height, targetY + targetH);
        int w = x1 - x0;
        int h = y1 - y0;
        if (w <= 0 || h <= 0)
        {
            mapped = default;
            return false;
        }

        int srcX = x0 - targetX;
        int srcY = y0 - targetY;
        int offsetX = x0 - virtualBox.X;
        int offsetY = y0 - virtualBox.Y;
        var uv = new Rect(
            srcX / (float)targetW,
            srcY / (float)targetH,
            w / (float)targetW,
            h / (float)targetH);
        mapped = new Legacy200TrimmedGlyphMap(srcX, srcY, w, h, offsetX, offsetY, w, h, uv);
        return true;
    }

    /// <summary>按 <c>cgm_legacy200_draw_sprite_text</c> 测量精灵字符串总宽：<c>max(0, sum(W + spacing) - spacing)</c>。</summary>
    public static int MeasureSpriteTextWidth(string sprite, ReadOnlySpan<char> text, int spacing)
    {
        var bounds = BoundsForSprite(sprite);
        int width = 0;
        bool any = false;
        for (int i = 0; i < text.Length; i++)
        {
            int index = text[i] - FirstChar;
            if ((uint)index >= (uint)bounds.Length) continue;
            width += bounds[index].Width + spacing;
            any = true;
        }
        return any ? Math.Max(0, width - spacing) : 0;
    }

    /// <summary>计算居中精灵文本的起始笔尖横坐标：<c>centerX - width * 0.5f</c>。</summary>
    public static float ComputeCenteredPenX(string sprite, ReadOnlySpan<char> text, float centerX, int spacing) =>
        centerX - MeasureSpriteTextWidth(sprite, text, spacing) * 0.5f;

    /// <summary>
    /// 零堆分配将居中精灵文本排版到 <paramref name="destination"/>（仅输出可见墨迹字符，空格仍推进笔尖）；
    /// 返回写入的可见字形数量。
    /// </summary>
    public static int LayoutCenteredSpriteText(
        string sprite,
        ReadOnlySpan<char> text,
        float centerX,
        float textY,
        int spacing,
        Span<Legacy200GlyphPlacement> destination)
    {
        var bounds = BoundsForSprite(sprite);
        float penX = ComputeCenteredPenX(sprite, text, centerX, spacing);
        int written = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            int index = c - FirstChar;
            if ((uint)index >= (uint)bounds.Length) continue;
            var box = bounds[index];
            if (c != ' ' && box.Width > 0 && box.Height > 0)
            {
                if (written >= destination.Length)
                    throw new ArgumentException("Destination span is too small for visible glyphs.", nameof(destination));
                destination[written++] = new Legacy200GlyphPlacement(c, index, penX, textY - 1f + box.Y, box);
            }
            penX += box.Width + spacing;
        }
        return written;
    }

    /// <summary>计算指定赛道宽度下的左侧 1px 黑框横坐标（默认 92px 时为 113）。</summary>
    public static int LeftBorderX(int playfieldWidth = DefaultPlayfieldWidth) =>
        160 - playfieldWidth / 2 - 1;

    /// <summary>计算指定赛道宽度下的右侧 1px 黑框横坐标（默认 92px 时为 207，宽赛道如 240px 时为 280）。</summary>
    public static int RightBorderX(int playfieldWidth = DefaultPlayfieldWidth) =>
        playfieldWidth == DefaultPlayfieldWidth ? 207 : 160 + playfieldWidth / 2;

    /// <summary>计算阶梯难度签底部连接线起点横坐标（<c>RightBorderX + 1</c>，默认 92px 时为 208）。</summary>
    public static int DifficultyConnectorStartX(int playfieldWidth = DefaultPlayfieldWidth) =>
        Math.Clamp(RightBorderX(playfieldWidth) + 1, 0, (int)CanvasWidth);

    /// <summary>返回指定 <paramref name="playfieldWidth"/> 的 ProxyHud 顶层外壳、暂停框与计分板几何。</summary>
    public static Legacy200ProxyShellGeometry GetProxyShellGeometry(int playfieldWidth = DefaultPlayfieldWidth) =>
        new(
            PlayfieldWidth: playfieldWidth,
            LeftBorderX: LeftBorderX(playfieldWidth),
            RightBorderX: RightBorderX(playfieldWidth),
            OverlayClipRect: new Rect(0f, 0f, CanvasWidth, GameplayFooterY),
            OverlayQuadRect: new Rect(0f, 0f, CanvasWidth, CanvasHeight),
            PauseOuterBlackRect: new Rect(0f, 1f, 76f, 15f),
            PauseInnerWhiteRect: new Rect(0f, 2f, 35f, 13f),
            PauseLabelX: 3f,
            PauseLabelY: 4f,
            CancelLabelX: 38f,
            CancelLabelY: 4f,
            ScoreboardBlackRect: new Rect(249f, 1f, 71f, 37f),
            ScoreboardTopPinkRect: new Rect(250f, 2f, 70f, 1f),
            ScoreboardUpperLeftPinkRect: new Rect(250f, 3f, 1f, 5f),
            ScoreboardLeftGradient: new Legacy200VerticalGradientRect(new Rect(250f, 8f, 1f, 23f), ScoreboardPinkRgb, ScoreboardCyanRgb),
            ScoreboardLowerLeftCyanRect: new Rect(250f, 31f, 1f, 5f),
            ScoreboardBottomCyanRect: new Rect(250f, 36f, 70f, 1f),
            CourseOverlayX: 0f,
            CourseOverlayY: 34f);

    /// <summary>
    /// 生成赛道两侧 1px 竖直黑框及 <c>y = 164</c> 赛道外侧水平黑底边（最多 4 个矩形）；
    /// 当 <c>playfieldWidth &gt;= 318</c> 时平滑夹取，不产生越界或负宽矩形。
    /// </summary>
    public static int BuildPlayfieldBorderRects(Span<Rect> destination, int playfieldWidth = DefaultPlayfieldWidth)
    {
        if (destination.Length < 4)
            throw new ArgumentException("Expected at least 4 border rectangle slots.", nameof(destination));

        int leftX = LeftBorderX(playfieldWidth);
        int rightX = RightBorderX(playfieldWidth);
        int n = 0;

        if (leftX >= 0 && leftX < (int)CanvasWidth)
            destination[n++] = new Rect(leftX, 0f, 1f, 164f);
        if (rightX >= 0 && rightX < (int)CanvasWidth)
            destination[n++] = new Rect(rightX, 0f, 1f, 164f);

        int leftBottomWidth = Math.Clamp(leftX + 1, 0, (int)CanvasWidth);
        if (leftBottomWidth > 0)
            destination[n++] = new Rect(0f, 164f, leftBottomWidth, 1f);

        int rightBottomStart = Math.Clamp(rightX, 0, (int)CanvasWidth);
        int rightBottomWidth = (int)CanvasWidth - rightBottomStart;
        if (rightBottomWidth > 0)
            destination[n++] = new Rect(rightBottomStart, 164f, rightBottomWidth, 1f);

        return n;
    }

    /// <summary>按难度帧编号解析 Legacy 2.0.0 难度底色（0=OPENING, 1=MIDDLE, 2=FINALE, 3=ENCORE, 4=SHATTER, 5=BACKSTAGE，未知自定义为白色）。</summary>
    public static uint DifficultyColorRgb(int difficultyFrame) => difficultyFrame switch
    {
        0 => OpeningColorRgb,
        1 => MiddleColorRgb,
        2 => FinaleColorRgb,
        3 => EncoreColorRgb,
        4 => ShatterColorRgb,
        5 => BackstageColorRgb,
        _ => CustomDifficultyColorRgb
    };

    /// <summary>按难度名称与 Backstage / Boundary Shatter 标志解析 Legacy 2.0.0 难度底色（与 <c>cgm_legacy200_draw_difficulty</c> 完全一致）。</summary>
    public static uint DifficultyColorRgb(string? difficultyName, bool backstage = false, bool boundaryShatter = false)
    {
        string normalized = (difficultyName ?? string.Empty).Trim().ToUpperInvariant();
        return normalized switch
        {
            "OPENING" or "OPENING_STORY" => OpeningColorRgb,
            "MIDDLE" or "MIDDLE_STORY" => MiddleColorRgb,
            "FINALE" or "FINALE_STORY" => FinaleColorRgb,
            "ENCORE" => backstage ? BackstageColorRgb : EncoreColorRgb,
            "ENCORE_STORY" => EncoreColorRgb,
            "BACKSTAGE" => BackstageColorRgb,
            "SHATTER" => ShatterColorRgb,
            _ => boundaryShatter ? ShatterColorRgb : CustomDifficultyColorRgb
        };
    }

    /// <summary>60 Hz 确定性 <c>17+++</c> 随机等级帧（0..25），保证预览、倒拖与实时渲染一致。</summary>
    public static int AnimatedDifficultyFrame(double timeSeconds)
    {
        uint tick = unchecked((uint)(long)Math.Floor(timeSeconds * 60.0));
        uint hash = unchecked((tick + 1) * 0x9e3779b9u);
        hash = unchecked((hash ^ (hash >> 16)) * 0x85ebca6bu);
        return (int)((hash ^ (hash >> 13)) % 26);
    }

    /// <summary>构造 Legacy 2.0.0 难度标签文本（<c>Level ...</c>，支持 <c>17+++</c> 60 Hz 跳变）。</summary>
    public static string FormatLevelText(string? level, double timeSeconds) =>
        "Level " + (string.Equals(level, "17+++", StringComparison.Ordinal)
            ? AnimatedDifficultyFrame(timeSeconds).ToString(CultureInfo.InvariantCulture)
            : (level ?? string.Empty));

    /// <summary>
    /// 生成 Legacy 2.0.0 右下角阶梯形难度标签矩形（<c>y = 152..164</c>，最多 8 个矩形）及白色文字绘制坐标。
    /// </summary>
    public static int BuildDifficultyTabRects(
        float textWidth,
        uint difficultyRgb,
        Span<Legacy200ColoredRect> destination,
        out float textX,
        out float textY,
        int playfieldWidth = DefaultPlayfieldWidth)
    {
        if (destination.Length < 8)
            throw new ArgumentException("Expected at least 8 rectangle slots for the difficulty tab.", nameof(destination));

        float x = 312f - textWidth;
        textX = 317f - textWidth;
        textY = 155f;

        int n = 0;
        static void Emit(Span<Legacy200ColoredRect> dest, ref int idx, Rect rect, uint rgb)
        {
            if (rect.W > 0f && rect.H > 0f)
                dest[idx++] = new Legacy200ColoredRect(rect, rgb);
        }

        Emit(destination, ref n, new Rect(x, 154f, 320f - x, 10f), difficultyRgb);
        Emit(destination, ref n, new Rect(x, 153f, 320f - x, 1f), 0xFFFFFFu);
        Emit(destination, ref n, new Rect(x - 1f, 153f, 1f, 11f), 0xFFFFFFu);
        Emit(destination, ref n, new Rect(x - 1f, 152f, 321f - x, 1f), 0x000000u);
        Emit(destination, ref n, new Rect(x - 2f, 152f, 1f, 11f), 0x000000u);

        int connectorStartX = DifficultyConnectorStartX(playfieldWidth);
        if (x > connectorStartX)
        {
            Emit(destination, ref n, new Rect(connectorStartX, 164f, 320f - connectorStartX, 1f), difficultyRgb);
            Emit(destination, ref n, new Rect(connectorStartX, 163f, Math.Max(0f, x - (connectorStartX + 1)), 1f), 0xFFFFFFu);
            Emit(destination, ref n, new Rect(connectorStartX, 162f, Math.Max(0f, x - (connectorStartX + 2)), 1f), 0x000000u);
        }
        else
        {
            Emit(destination, ref n, new Rect(x, 164f, 320f - x, 1f), difficultyRgb);
            Emit(destination, ref n, new Rect(x - 1f, 164f, 1f, 1f), 0xFFFFFFu);
            Emit(destination, ref n, new Rect(x - 2f, 163f, 1f, 2f), 0x000000u);
        }

        return n;
    }

    /// <summary>返回含弹跳偏移的 Legacy 2.0.0 顶部连击/计数文本锚点（<c>centerX=160, textY=1+bounce, spacing=0</c>）。</summary>
    public static Legacy200SpriteTextAnchor ComboAnchor(float bounceOffset = 0f) =>
        new(ComboFontSprite, ComboCenterX, ComboBaseTextY + bounceOffset, ComboSpacing);

    /// <summary>按原版 <c>string(round(value))</c>（四舍六入五成双，InvariantCulture）格式化即时非滚动整数分值。</summary>
    public static string FormatInstantScore(double score) =>
        Math.Round(score).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 按 GameMaker <c>string_format(accuracy, 3, 2)</c>（InvariantCulture，整数位不足 3 位左补空格）格式化准确率读数。
    /// </summary>
    public static string FormatPaddedAccuracy(double accuracyPercent, bool appendPercent = true)
    {
        string core = accuracyPercent.ToString("0.00", CultureInfo.InvariantCulture).PadLeft(6, ' ');
        return appendPercent ? core + "%" : core;
    }

    /// <summary>样式 1 判定显示在 Legacy 2.0.0 下将 <c>sp_judgements_2</c> 替换为 <c>sp_judgements</c>（保留缩放弹跳）。</summary>
    public static string? ResolveJudgementSprite(int judgementMode, bool legacyUi) => judgementMode switch
    {
        1 => legacyUi ? ClassicJudgementSprite : ModernJudgementSprite,
        2 => ClassicJudgementSprite,
        _ => null
    };

    /// <summary>按原版补丁规则：仅当启用 Legacy 2.0.0 UI 且当前精灵为 <c>sp_judgements_2</c> 时替换为 <c>sp_judgements</c>。</summary>
    public static string ResolveJudgementSprite(string spriteName, bool legacyUi) =>
        legacyUi && string.Equals(spriteName, ModernJudgementSprite, StringComparison.Ordinal)
            ? ClassicJudgementSprite
            : spriteName;
}
