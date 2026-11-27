using System.Text.Json;
using System.Text.Json.Serialization;
using NullifiedVS.Gameplay;
using NullifiedVS.RhythmRendering;

// 两个宿主分别编译本程序；每个场景使用同样的谱面、时间序列和游戏状态。
var results = new List<object>();
foreach (string sample in new[] { "ImageObjects162", "TextObjects" })
{
    string path = Path.Combine(args[0], sample, "ENCORE.vsc");
    var chart = TextChartReader.Load(path);
    if (chart.GimmickObject != "obj_custom_gimmick") throw new InvalidDataException(path);
    var timeline = new NativeEffectTimeline(new RhythmSession(chart, 120));

    foreach (double ms in new double[] { 0, 125, 500, 1000, 2311, 4100, 6200, 8999 })
    {
        var frame = timeline.Evaluate(ms);
        results.Add(new { sample, ms, frame.CustomImages, frame.Text, frame.Globals,
            frame.Events, frame.SongSeeks, frame.Unimplemented });
    }
}
File.WriteAllText(args[1], JsonSerializer.Serialize(results, new JsonSerializerOptions
{
    IncludeFields = true,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
}));
