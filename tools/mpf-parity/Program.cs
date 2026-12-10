using NullifiedVS.Gameplay;
using NullifiedVS.RhythmRendering;
using System.Text.Json;
if(args.Contains("--benchmark"))
{
    TimelineBenchmark.Run(args);
    return;
}
var results = new List<object>();
bool sampleImages = args.Contains("--images");
bool sampleTimeline = args.Contains("--timeline");
foreach (string path in args.Skip(1).Where(path => path is not ("--images" or "--timeline")))
{
#if MERGED
    var chart = TextChartReader.Load(path);
#else
    var chart = Path.GetExtension(path).Equals(".vsb",StringComparison.OrdinalIgnoreCase) ? VsbChartReader.Load(path) : TextChartReader.Load(path);
#endif
    var game = new RhythmSession(chart, 120);
    var custom = new CustomGimmickPlayback(game, 5, 0);
    var diagnostics = new List<string>();
    custom.Mpf.Diagnostic = diagnostics.Add;
    if(sampleTimeline)
    {
        string chartName=Path.GetFileName(Path.GetDirectoryName(path))!;
        results.Add(new { chartName,custom.Timeline.End,callbacks=custom.Timeline.Callbacks
            .Select(c=>new { c.Time,c.Name,c.Value,c.Index,c.SourceOrder }).ToArray(),
            diagnostics=custom.Chart.Diagnostics.Select(d=>new {d.Line,d.Message,d.Error}).ToArray() });
    }
    for (int i = 0; i <= 80 * 4; i++)
    {
        double time = i * .25;
        // 实时前进，两端按相同的 60 Hz 中间 tick 执行。
#if MERGED
        custom.Mpf.Advance(time,false);
#else
        custom.Mpf.Advance(time);
#endif
        if(sampleTimeline)
        {
            var values = custom.Timeline.Tracks.Keys.OrderBy(k=>k.Name,StringComparer.Ordinal).ThenBy(k=>k.Proxy)
                .Select(k=>new{k.Name,k.Proxy,Value=custom.Timeline.Get(k.Name,time,k.Proxy)}).ToArray();
            results.Add(new {time,values});
            continue;
        }
        if (sampleImages)
        {
            // 逐元素序列化矩阵，避免默认 JSON 忽略 Matrix3x2 字段。
            var images = custom.ImageFrames(time).Select(image => new
            {
                File = Path.GetFileName(image.File), image.Width, image.Height, image.Frames, image.Frame,
                image.Matrix.M11, image.Matrix.M12, image.Matrix.M21, image.Matrix.M22, image.Matrix.M31, image.Matrix.M32,
                image.Rgb, image.Alpha, image.Priority
            });
            results.Add(new { chart = Path.GetFileName(Path.GetDirectoryName(path)), time, images = images.ToArray() });
            continue;
        }
        var writes = custom.Mpf.Keys.OrderBy(k => k.Name, StringComparer.Ordinal).ThenBy(k => k.Proxy)
            .Select(k => (object)new { k.Name, k.Proxy, Value = custom.Mpf.Get(k.Name, time, k.Proxy) }).ToArray();
        results.Add(new { chart = Path.GetFileName(Path.GetDirectoryName(path)), time, writes, callbacks = custom.Mpf.Callbacks.ToArray(), judgments = game.Counts.Total, diagnostics = diagnostics.ToArray() });
    }
}
File.WriteAllText(args[0], JsonSerializer.Serialize(results));
