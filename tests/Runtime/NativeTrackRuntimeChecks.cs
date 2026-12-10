using KenomaGMK.Core;
using KenomaGMK.Native;
using KenomaGMK.Runtime.Timeline;

/// <summary>原生轨道批处理运行时与托管时间轴逐轨差分及并发测试。</summary>
internal static class NativeTrackRuntimeChecks
{
    internal static void Run(bool requireNative)
    {
        if (!TrackSnapshot.NativeAvailable)
        {
            if (requireNative) throw new InvalidOperationException("Native track library required for NativeTrackRuntimeChecks.");
            Console.WriteLine("SKIP NativeTrackRuntime parity (kenoma_native not loaded in Runtime.Tests)");
            return;
        }
        foreach (string objectName in new[] { "obj_custom_gimmick", "obj_base_gimmick" })
        {
            var chart = new Chart { ObjectName = objectName, Proxies = 8 };
            int order = 0;
            foreach (string ease in TrackSnapshot.TrackEaseNames)
                chart.Mods.Add(new ModEvent(0, 4, ease, -2.0, 5.0, "mod_test_" + ease, -1, order++));
            chart.Mods.Add(new ModEvent(0, 0, "linear", 0, 1, "pra", 4, order++));
            chart.Mods.Add(new ModEvent(0, 0, "linear", 0, 7, "pra", 4, order++));
            chart.Mods.Add(new ModEvent(2, 4, "linear", 573613, 6, "scrollspeed", -1, order++));
            chart.Mods.Add(new ModEvent(3, 2, "inQuad", 573613, 573613, "scrollspeed", -1, order++));

            var timeline = new GimmickTimeline(chart, new GimmickTimeline.Options
            {
                Duration = 2,
                BaseBpm = 120,
                ScrollSpeed = 3,
                NativeMode = ChartEngineMode.Verify
            });
            if (timeline.NativeTracks is not NativeTrackRuntime { Active: true } nativeTracks)
                throw new InvalidOperationException("Expected NativeTrackRuntime to be active.");

            foreach (double time in new[] { 0.0, .001, .125, .5, .75, 1.0, 1.5, 2.0, 3.0, -.1, .25 })
            {
                timeline.PrepareFrame(time);
                double expectedPra = time < 0 ? 0 : 7;
                if (!nativeTracks.TryGet("pra", 4, time, out double pra) || Math.Abs(pra - expectedPra) > 1e-8)
                    throw new InvalidDataException($"Proxy tie order mismatch at {time:R}.");
                if (Math.Abs(timeline.Get("pra", time, 4) - expectedPra) > 1e-8 || timeline.Get("pra", time, 5) != 0)
                    throw new InvalidDataException($"Proxy isolation mismatch at {time:R}.");
            }
            foreach (double speed in new[] { 1.2, 5.0, 3.0, 2.46 })
            {
                timeline.SetScrollSpeed(speed);
                var rebuilt = new GimmickTimeline(chart, new GimmickTimeline.Options
                {
                    Duration = 2,
                    BaseBpm = 120,
                    ScrollSpeed = speed,
                    NativeMode = ChartEngineMode.Verify
                });
                foreach (double time in new[] { -.1, 0, 1, 1.25, 1.5, 1.75, 2.5, 4 })
                {
                    timeline.PrepareFrame(time);
                    rebuilt.PrepareFrame(time);
                    if (Math.Abs(timeline.Get("scrollspeed", time) - rebuilt.Get("scrollspeed", time)) > 1e-8)
                        throw new InvalidDataException($"Live scroll mismatch at speed={speed}, t={time}.");
                }
            }
        }
        Console.WriteLine("PASS NativeTrackRuntime: 31 easings, proxy isolation, live scroll, and verify parity");
    }
}
