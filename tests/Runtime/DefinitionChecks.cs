using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Core;

internal static class DefinitionChecks
{
    private readonly struct Inputs : ScalarExpression.IInputs
    {
        public double Mod(string name) => name == "speed" ? 2 : 3;
        public double Resource(string name,int component) => name == "location" && component == 1 ? 5 : throw new Exception();
    }

    internal static void Run()
    {
        var expression = new ScalarExpression { Constant = 1, TimeScale = 2, BeatScale = .5,
            Mods = ["speed"], Parameter = "location", ParameterIndex = 1, MultiplyMods = ["lane"],
            MultiplyTime = true, Floor = true, Maximum = 59, Wrap = 7 };
        if (expression.Sample(2, 8, new Inputs(), .5, 2) != 3)
            throw new Exception("标量表达式的资源、乘法、限幅和取余顺序");
        DrawingTween[] tweens = [new() { Property="x", From=1, To=5, Duration=2 },
            new() { Property="x", Delay=1, From=50, To=99 }, new() { Property="alpha", To=0 }];
        if (DrawingTween.Value(tweens,"x",.5,0,Easings.Eval) != 2 ||
            DrawingTween.Value(tweens,"x",1,0,Easings.Eval) != 99)
            throw new Exception("同一属性的多段声明顺序");
        Console.WriteLine("PASS 原版标量表达式和绘制缓动");
    }
}
