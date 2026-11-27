using KenomaGMK.Runtime.Events;

/// <summary>固定清除时刻、开放重启上界、零时长和并行轨道覆盖。</summary>
internal static class CallbackFadeChecks
{
    internal static void Run()
    {
        double[] times = [1, 2, 4, 5];
        CallbackFade At(double t) => CallbackFade.Evaluate(t, times, 3, true);
        if (At(0).Progress != 0 || At(2).Progress != 0 || At(3).Progress != 1d / 3 || At(5).Progress != 2d / 3)
            throw new InvalidDataException("fade restart boundary");
        if (At(3).YieldsTo(3, 3, 2) || At(5).YieldsTo(5, 2, 2) || !At(5).YieldsTo(5, 2, 3)
            || !At(5).YieldsTo(5, 4, 0) || At(5).YieldsTo(5, 6, 0))
            throw new InvalidDataException("fade explicit track precedence");
        if (CallbackFade.Evaluate(1, times, 0, true).Progress != 1 ||
            CallbackFade.Evaluate(10, [], 1, true).Completed || CallbackFade.Evaluate(5, times, 3, false).Progress != 1)
            throw new InvalidDataException("zero duration or absent event");
        Console.WriteLine("PASS Callback fade: 12 assertions");
    }
}
