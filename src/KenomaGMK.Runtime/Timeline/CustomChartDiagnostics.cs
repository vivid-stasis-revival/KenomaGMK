using System.Text.RegularExpressions;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Particles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>针对 obj_custom_gimmick 报告配置作用域、未登记的 mod、缺失的图片和文本声明。</summary>
public static class CustomChartDiagnostics
{
    /// <summary>向谱面追加静态诊断。hasNoiseTexture、hasSceneGlow 和 hasParticleGlow 由实际渲染资源决定。</summary>
    public static void Report(Chart chart, CustomTimeline timeline, bool hasNoiseTexture, bool hasSceneGlow, bool hasParticleGlow)
    {
        var ignored = timeline.NoOps.Select(n => (n.Line, n.Name)).ToHashSet();
        if (chart.Mods.Any(e => e.Name == "drawdist"))
            chart.Diagnostics.Add(new("renderer", 0, "drawdist: evaluated onto its track, but the original build's live note renderer never reads it (only the retired obj_noteNormal pooling path does), so it has no visible effect here either."));
        var scoped = timeline.NoOps.Where(n => n.Name != "fx_colorise").Select(n => n.Name).Distinct().ToArray();
        if (scoped.Length > 0) chart.Diagnostics.Add(new("compatibility/scope", 0, "Original game skips these controls for this object/configuration: " + string.Join(", ", scoped) + ". See sourceNoOps in the report for source evidence."));
        foreach (var group in chart.Mods.Where(e => !ignored.Contains((e.SourceLine, e.Name)) && !ChartModNames.Supported.Contains(e.Name)
            && !VspImages.TryMod(e.Name, out _, out _) && !TextCues.TryMod(e.Name, out _, out _)).GroupBy(e => Regex.Replace(e.Name, @"\d+$", "*")))
            chart.Diagnostics.Add(new("renderer", 0, $"Unsupported mod: {group.Key} ({group.Count()} events, {group.Select(e => e.Name).Distinct().Count()} names retained)."));
        var images = chart.Mods.Select(e => VspImages.TryMod(e.Name, out _, out var id) ? id : null).OfType<string>()
            .Where(id => !chart.ImageNames.Contains(id)).Distinct().ToArray();
        if (images.Length > 0) chart.Diagnostics.Add(new("images", 0, $"{images.Length} undeclared image IDs; load matching .vsp and image assets. First: {string.Join(", ", images.Take(8))}"));
        var texts = chart.Mods.Where(e => TextCues.TryMod(e.Name, out var kind, out var id) && !chart.TextNames.Contains(id)
            && !(kind is "textX" or "textY" && id.EndsWith('b') && chart.TextNames.Contains(id[..^1]))).Select(e => e.Name).Distinct().ToArray();
        if (texts.Length > 0) chart.Diagnostics.Add(new("text", 0, $"Text tracks without matching text files: {string.Join(", ", texts.Take(8))}"));
        if (!hasNoiseTexture && chart.Mods.Any(e => e.Name == "uhnoise")) chart.Diagnostics.Add(new("renderer", 0, "Horizontal noise uses the custom shader with deterministic substitute noise; exact original texture is unavailable."));
        if (chart.Mods.Any(e => e.Name == "fx_underwater" && (e.To != 0 || e.From != 0))) chart.Diagnostics.Add(new("renderer", 0, "Underwater uses the original filter and noise texture with fallback layer settings; exact FX_underwater room settings are unavailable. An external profile can now supply this layer."));
        foreach (var group in chart.Mods.Where(e => e.Name is "video" or "spinradius" or "spiny" or "spinx").GroupBy(e => e.Name))
            if (group.Any(e => e.To != 0 || e.From != 0)) chart.Diagnostics.Add(new("renderer", 0, $"{group.Key}: value evaluated, drawing behavior not implemented in v0.1.0."));
        double duration = Math.Min(timeline.End,3600);
        IEnumerable<BurstEvent> Events(Func<ModEvent,bool> accepts) => chart.Mods.Where(accepts)
            .OrderBy(e=>e.Beat).ThenBy(e=>e.Order).Select(e=>new BurstEvent(e.Name,timeline.Bpm.Time(e.Beat),e.From,e.To,e.Order));
        BurstSchedule.Plaudite(Events(e=>e.Name=="plaudite_pburst" && e.Proxy==-1),duration,chart.Diagnostics.Add);
        BurstSchedule.Side(Events(e=>e.Name is "pburstleft" or "pburstright"),duration,chart.Diagnostics.Add);
        if (!hasSceneGlow && timeline.Tracks.Where(k => k.Key.Name == "fx_glow").SelectMany(k => k.Value).Any(s => s.Data.To > 0 || s.Duration > 0 && s.Data.From > 0))
            chart.Diagnostics.Add(new("renderer", 0, "Scene glow requires the original FX_glow layer settings; the missing layer is not rendered."));
        if (!hasParticleGlow) chart.Diagnostics.Add(new("renderer", 0, "Background particle glow requires the original glow layer settings; the missing layer is not rendered."));
    }
}
