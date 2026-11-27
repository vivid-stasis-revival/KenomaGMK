using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Skins;

/// <summary>两种换肤锁存边界与冻结中遮罩星体的连续位移。</summary>
internal static class StarSkinChecks
{
    internal static void Run()
    {
        double Overlay(double t) => t < .5 ? .5 : t < 1 ? 1 : t < 2 ? 0 : .5;
        var custom = new PartialSkinBlendState(3, true, [2.5], Overlay);
        var native = new PartialSkinBlendState(3, false, [], Overlay);
        if (!custom.Sample(2).Active || custom.Sample(2.5).Active || !native.Sample(2.6).Direct)
            throw new InvalidDataException("换肤事件与量化透明度的锁存顺序错误。");

        double Get(string name,double t) => name switch
        {
            "starspd_multiplier" or "starspd_low" or "starspd_high" => 1,
            "active_startrans" => t <= .5 || t > 1.5 ? 1 : 0,
            "starspawner_timer" => 1000,
            _ => 0
        };
        var stars = new CustomStarTimeline(Get, message=>throw new InvalidDataException(message), 2, true);
        var first = stars.At(.5,true).Single();
        if (stars.At(1,true).Any() || stars.At(1.5+1d/60,true).Single().Y - first.Y != 1
            || stars.At(.5,true).Single() != first)
            throw new InvalidDataException("关闭遮罩期间累计了星体行程，或回退结果有变化。");
        Console.WriteLine("PASS Custom stars and skin latch");
    }
}
