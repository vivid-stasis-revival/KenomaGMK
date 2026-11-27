using KenomaGMK.Runtime.Mpf;

/// <summary>验证跨 tick 延迟队列、重叠写入、激活顺序与重置。</summary>
internal static class MpfScheduleChecks
{
    internal static void Run()
    {
        foreach (var order in new[] { MpfWriteOrder.Registration, MpfWriteOrder.Activation })
        {
            var values = new List<double>();
            var callbacks = new List<MpfCallback>();
            var queue = new MpfSchedule(order, 1e-9, false, (_, p) => p, (_, _, v, _) => values.Add(v), callbacks.Add);
            queue.Tween("a", 0, 2, 4, "linear", 10, 20, 0);
            queue.Tween("a", 0, 1, 4, "linear", 1, 1, .1);
            queue.SetAtBeat("a", 0, 1.5, 30);
            queue.SetAtBeat("a", 0, 1, 40);
            queue.SetAtTime("a", 0, 1.5, 50);
            queue.Callback("test", 1, 2, 3, 4);
            queue.Advance(1, 0);
            if (values.Single() != 1 || callbacks.Single() != new MpfCallback("test", 1, 2, 3, 4, 5))
                throw new InvalidDataException("callback ordering or first activation");
            values.Clear();
            queue.Advance(2, 2);
            double[] expected = order == MpfWriteOrder.Registration ? [30, 40, 50, 10, 1] : [30, 40, 50, 1, 10];
            if (!values.SequenceEqual(expected)) throw new InvalidDataException("overlapping tween order");
            queue.Reset();
            values.Clear();
            queue.Advance(5, 5);
            if (values.Count != 0 || callbacks.Count != 1) throw new InvalidDataException("reset repeated an event");
            queue.Tween("z", -1, 5, 5, "linear", 10, 20, 0);
            queue.Advance(5, 5);
            queue.Advance(6, 6);
            if (values.Single() != 20) throw new InvalidDataException("instantaneous tween");
        }
        Console.WriteLine("PASS MPF schedules: 8 checks");
    }
}
