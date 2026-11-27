using KenomaGMK.Runtime.Sequence;
using KenomaGMK.Runtime.Interludes;
using KenomaGMK.Runtime.Particles;

internal static class PresentationChecks
{
    // 测试动作只提供公共层使用的视觉参数。
    private sealed record Action(string Kind, string? Id = null, string? Sprite = null, int Frame = 0,
        double? X = null, double? Y = null, double Scale = 1, bool Mirror = false, double? From = null,
        double To = 1, double Duration = 0, uint ColorBgr = 0xffffff, bool Bounce = true) : IPortraitAction;

    internal static void Run()
    {
        var scene = new PortraitScene("sky");
        scene.Apply(new Action("portrait-create", "p", "face", 2, 10, 20), 0);
        scene.Apply(new Action("portrait-move", "p", X: 42, Y: 0, Duration: 2), 1);
        var pose = scene.At(2).Single();
        if (pose.X != 41 || pose.Y != 20 || pose.Frame != 2) throw new Exception("立绘缓动或 Y=0 兼容");
        scene.Apply(new Action("portrait-flip", "p"), 2);
        var flipped = scene.At(2).Single();
        if (!flipped.Mirror || flipped.Y != 30) throw new Exception("立绘弹跳");
        scene.Apply(new Action("portrait-destroy"), 4);
        if (scene.At(4).Any()) throw new Exception("批量销毁立绘");
        string text = "`e{jitter}AB`e{normal}";
        if (InterludeTiming.PreviewDuration(null,text,0,1,2,.5) != 1.5 ||
            InterludeTiming.FullyRevealed(text,19,false) || !InterludeTiming.FullyRevealed(text,20,false))
            throw new Exception("剧情显示时钟");
        uint seed = 1;
        var y = ParticleMotion.DirectionalY(ref seed);
        var dust = ParticleMotion.DirectionalChild(false, ref seed);
        if (y != 5 || dust.X != 330 || dust.Velocity >= 0 || seed != 2647435461u ||
            ParticleMotion.InInverseMask(119) || !ParticleMotion.InInverseMask(120) ||
            ParticleMotion.OutsideField(370,230) || !ParticleMotion.OutsideField(371,230))
            throw new Exception("定向粒子种子或回收边界");
        Console.WriteLine("PASS 剧情立绘、确认、自动阅读和确定性粒子");
    }
}
