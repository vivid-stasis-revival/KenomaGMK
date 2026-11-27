using NullifiedVS.Gameplay;
using NullifiedVS.RhythmRendering;
using System.Diagnostics;
using System.Text.Json;

/// <summary>使用同一 NVS Gameplay 时钟和输入文件测量自制谱的启动与基础轨道读取。</summary>
static class TimelineBenchmark
{
    internal static void Run(string[] args)
    {
        var runs=new List<object>();
        foreach(string path in args.Skip(1).Where(a=>a!="--benchmark"))
        {
            var chart=TextChartReader.Load(path);
            var session=new RhythmSession(chart,120);
            for(int round=-1;round<7;round++)
            {
                long before=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                var custom=new CustomGimmickPlayback(session,5,0);
                var init=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                long initBytes=GC.GetAllocatedBytesForCurrentThread()-before;
                var keys=custom.Timeline.Tracks.Keys.OrderBy(k=>k.Name,StringComparer.Ordinal).ThenBy(k=>k.Proxy).ToArray();
                before=GC.GetAllocatedBytesForCurrentThread();
                start=Stopwatch.GetTimestamp();
                double sum=0;
                for(int frame=0;frame<1200;frame++)
                    foreach(var key in keys) sum+=custom.Timeline.Get(key.Name,frame/60d,key.Proxy);
                var sample=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                long sampleBytes=GC.GetAllocatedBytesForCurrentThread()-before;
                if(round>=0)runs.Add(new{chart=Path.GetFileName(Path.GetDirectoryName(path)),round,init,initBytes,sample,sampleBytes,channels=keys.Length,sum});
            }
        }
        File.WriteAllText(args[0],JsonSerializer.Serialize(runs));
    }
}
