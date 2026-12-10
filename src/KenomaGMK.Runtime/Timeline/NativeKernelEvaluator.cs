using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>
/// 离线闭式求值与实时 60 Hz 步进执行共用的 12 个原版逐帧内核数学实现。
/// 保证两套时间驱动模式执行同一公式。
/// </summary>
public static class NativeKernelEvaluator
{
    public static double SignedRandom(double beat, double rate, int draw) =>
        ParticleMotion.Hash(unchecked((uint)(long)Math.Floor(beat * rate) * 65537u + (uint)draw * 9781u + 731u)) * 2 - 1;

    /// <summary>在步进式运行时上执行一个逐帧函数程序并写入所有受影响轨道；toggleX 由调用方跨帧持有。</summary>
    public static void ExecuteStepped(
        GimmickFunctionProgram program,
        double beat,
        int proxyCount,
        Func<string, int, double> readMod,
        Action<int, string, double> writeProxy,
        Action<string, double> writeGlobal,
        ref double toggleX)
    {
        double M(string name, int proxy = -1) => readMod(name, proxy);
        double N(string name, double fallback = 0) => program.Parameters.GetValueOrDefault(name, fallback);
        void P(int index, string name, double value)
        {
            if (index >= 0 && index < proxyCount) writeProxy(index, name, value);
        }

        double phase = beat * Math.PI / 16, radius = M("spinradius");
        switch (program.Kernel)
        {
            case "orbit-primary":
                P(0, "prx", 90 * Math.Sin(phase) * radius);
                P(0, "pry", 60 * Math.Cos(beat * Math.PI / 8) * radius);
                P(0, "prrz", 20 * Math.Cos(beat * Math.PI / 8) * radius);
                break;
            case "orbit-secondary":
                P(1, "prxb", 90 * Math.Sin(phase) * radius);
                P(1, "pryb", 30 * Math.Cos(beat * Math.PI / 8) * radius);
                P(1, "prrzb", 10 * Math.Cos(beat * Math.PI / 8) * radius);
                break;
            case "orbit-quad":
                for (int p = 0; p < Math.Min(4, proxyCount); p++)
                {
                    double a = phase + p * Math.PI * .5;
                    P(p, "prx", 90 * Math.Sin(a) * radius);
                    P(p, "pry", (-90 * M("spiny") + 90 * Math.Cos(a)) * radius);
                }
                break;
            case "jitter-x":
                for (int p = 0; p < Math.Min(8, proxyCount); p++)
                    P(p, "prxd", SignedRandom(beat, 32, p * 2 + 1) * M("prvib", p));
                break;
            case "oscillate-flat":
            case "oscillate-perspective":
                for (int p = 0; p < Math.Min(4, proxyCount); p++)
                {
                    double wig = M("wiggly") * (program.Kernel == "oscillate-flat" ? .75 : .55 + .45 * Math.Cos(beat * Math.PI * .5));
                    double speed = program.Kernel == "oscillate-flat" || beat <= N("speedChangeBeat") ? 3 : 4;
                    double a = (beat - N("phaseOriginBeat")) * Math.PI * speed + Math.PI * .5 * p;
                    P(p, "prxc", M("spinradiusx") * (-1.5 + p) * (.5 + .5 * Math.Cos(beat * Math.PI * .5)) + M("float") * (-1.5 + p));
                    P(p, "prrx", Math.Cos(a) * wig);
                    P(p, "prry", Math.Sin(a) * wig);
                    P(p, "prrzb", Math.Cos(a) * wig * .25);
                }
                break;
            case "orbit-perspective":
                for (int p = 0; p < Math.Min(4, proxyCount); p++)
                {
                    double quadrant = Math.PI * .5 * p + Math.PI;
                    double a = ((N("phaseOffset", 16) * Math.PI + (beat - N("phaseOriginBeat")) * Math.PI / N("phasePeriod", 12) - quadrant) % (Math.PI * .5)) + quadrant;
                    double fl = M("float");
                    P(p, "prx", Math.Cos(a) * M("spinradiusx") + 20 * fl * Math.Sin(a * 2));
                    P(p, "pry", 20 * fl * Math.Cos(a * 2));
                    P(p, "przm", 1 - Math.Sin(a) * M("spinradiusz"));
                    P(p, "przy", (((p % 2 == 0 && beat % 12 < 6) || (p % 2 == 1 && beat % 12 >= 6)) ? M("fakezy") : 1) * M("fakezyb"));
                    P(p, "prrz", 10 * fl * Math.Sin(a * 2));
                }
                break;
            case "swirl":
                for (int p = 0; p < Math.Min(8, proxyCount); p++)
                {
                    int i = p % 4;
                    double a = 2.0734511513692637 * i;
                    double b = 1.0367255756846319 * ((i + (p >= 4 ? .5 : 0)) / 4.0);
                    P(p, "prxc", M("float") * (.8 * Math.Sin(a + beat * Math.PI * .25) + .4 * Math.Sin(a + beat * Math.PI * .8 * .2)) + M("spinradiusx") * .8 * Math.Sin(b + beat * Math.PI * .125));
                    P(p, "pryc", M("float") * (.6 * Math.Cos(a + beat * Math.PI * .18) + .47 * Math.Cos(a + beat * Math.PI * .8 * .23)) + M("spinradiusx") * .6 * Math.Cos(b + beat * Math.PI * .25));
                    P(p, "prrzb", M("float") * (.4 * Math.Sin(a + beat * Math.PI * .13) + .2 * Math.Cos(a + beat * Math.PI * .8 * .16)));
                }
                break;
            case "toggle-x":
                for (int p = 0; p < Math.Min(4, proxyCount); p++) P(p, "prxc", M("spinradiusx") * toggleX);
                toggleX = -toggleX;
                break;
            case "camera-jitter":
                writeGlobal("posx", SignedRandom(beat, 32, 0) * M("vib") * .02);
                writeGlobal("posy", SignedRandom(beat, 32, 1) * M("vib") * .02);
                break;
            case "window-orbit":
                double angle = M("spinang") * Math.PI / 180;
                writeGlobal("tx2", M("spinrad") * Math.Cos(angle));
                writeGlobal("ty2", M("spinrad") * .5625 * Math.Sin(angle) + M("siny") * Math.Sin(beat * Math.PI * .5));
                writeGlobal("tx3", SignedRandom(beat, 8, 0) * M("vib"));
                writeGlobal("ty3", SignedRandom(beat, 8, 1) * M("vib"));
                break;
            case "camera-twist":
                writeGlobal("posx", SignedRandom(beat, 32, 0) * M("vibx") * .02);
                writeGlobal("posy", SignedRandom(beat, 32, 1) * M("viby") * .02);
                foreach (var window in program.Windows)
                {
                    if (beat <= window.Start || beat >= window.End) continue;
                    if (window.Toggle)
                    {
                        writeGlobal("sina", .15 * M("flicker") + .15 * Math.Cos(beat * 1.5));
                        writeGlobal("flicker", -M("flicker"));
                    }
                    else if (beat < N("twistTransitionBeat"))
                    {
                        writeGlobal("twx1", .5 + .2 * Math.Sin(beat * .25));
                        writeGlobal("twx2", .5 - .2 * Math.Sin(beat * .25));
                        writeGlobal("twy1", .6 + .25 * Math.Cos(beat * .25));
                        writeGlobal("twy2", .6 - .25 * Math.Cos(beat * .25));
                    }
                    else
                    {
                        writeGlobal("twx1", .7);
                        writeGlobal("twx2", .3);
                        writeGlobal("twy1", .6 + .3 * Math.Cos(beat * .125));
                        writeGlobal("twy2", .6 - .3 * Math.Cos(beat * .125));
                    }
                }
                break;
        }
    }

    /// <summary>按通道闭式计算除 toggle 奇偶外的所有内核输出；供随机跳转时间轴复用同一数学公式。</summary>
    public static bool TryEvaluateStatelessChannel(
        GimmickFunctionProgram program,
        string name,
        int proxy,
        double beat,
        Func<string, int, double> readMod,
        out double value)
    {
        double N(string key, double fallback = 0) => program.Parameters.GetValueOrDefault(key, fallback);
        double radius = readMod("spinradius", -1), phase = beat * Math.PI / 16;
        switch (program.Kernel)
        {
            case "orbit-primary":
                value = name == "prx" ? 90 * Math.Sin(phase) * radius : (name == "pry" ? 60 : 20) * Math.Cos(beat * Math.PI / 8) * radius;
                return true;
            case "orbit-secondary":
                value = name == "prxb" ? 90 * Math.Sin(phase) * radius : (name == "pryb" ? 30 : 10) * Math.Cos(beat * Math.PI / 8) * radius;
                return true;
            case "orbit-quad":
                phase += proxy * Math.PI * .5;
                value = (name == "prx" ? 90 * Math.Sin(phase) : -90 * readMod("spiny", -1) + 90 * Math.Cos(phase)) * radius;
                return true;
            case "jitter-x":
                value = SignedRandom(beat, 32, proxy * 2 + 1) * readMod("prvib", proxy);
                return true;
            case "oscillate-flat":
            case "oscillate-perspective":
                double floatValue = readMod("float", -1), wig = readMod("wiggly", -1) * (program.Kernel == "oscillate-flat" ? .75 : .55 + .45 * Math.Cos(beat * Math.PI * .5));
                double speed = program.Kernel == "oscillate-flat" || beat <= N("speedChangeBeat") ? 3 : 4;
                phase = (beat - N("phaseOriginBeat")) * Math.PI * speed + Math.PI * .5 * proxy;
                value = name switch
                {
                    "prxc" => readMod("spinradiusx", -1) * (-1.5 + proxy) * (.5 + .5 * Math.Cos(beat * Math.PI * .5)) + floatValue * (-1.5 + proxy),
                    "prrx" => Math.Cos(phase) * wig,
                    "prry" => Math.Sin(phase) * wig,
                    _ => Math.Cos(phase) * wig * .25
                };
                return true;
            case "orbit-perspective":
                double quadrant = Math.PI * .5 * proxy + Math.PI;
                phase = ((N("phaseOffset", 16) * Math.PI + (beat - N("phaseOriginBeat")) * Math.PI / N("phasePeriod", 12) - quadrant) % (Math.PI * .5)) + quadrant;
                double fl = readMod("float", -1);
                value = name switch
                {
                    "prx" => Math.Cos(phase) * readMod("spinradiusx", -1) + 20 * fl * Math.Sin(phase * 2),
                    "pry" => 20 * fl * Math.Cos(phase * 2),
                    "przm" => 1 - Math.Sin(phase) * readMod("spinradiusz", -1),
                    "przy" => (((proxy % 2 == 0 && beat % 12 < 6) || (proxy % 2 == 1 && beat % 12 >= 6)) ? readMod("fakezy", -1) : 1) * readMod("fakezyb", -1),
                    _ => 10 * fl * Math.Sin(phase * 2)
                };
                return true;
            case "swirl":
                int i = proxy % 4;
                double a = 2.0734511513692637 * i;
                double b = 1.0367255756846319 * ((i + (proxy >= 4 ? .5 : 0)) / 4.0);
                value = name switch
                {
                    "prxc" => readMod("float", -1) * (.8 * Math.Sin(a + beat * Math.PI * .25) + .4 * Math.Sin(a + beat * Math.PI * .8 * .2)) + readMod("spinradiusx", -1) * .8 * Math.Sin(b + beat * Math.PI * .125),
                    "pryc" => readMod("float", -1) * (.6 * Math.Cos(a + beat * Math.PI * .18) + .47 * Math.Cos(a + beat * Math.PI * .8 * .23)) + readMod("spinradiusx", -1) * .6 * Math.Cos(b + beat * Math.PI * .25),
                    _ => readMod("float", -1) * (.4 * Math.Sin(a + beat * Math.PI * .13) + .2 * Math.Cos(a + beat * Math.PI * .8 * .16))
                };
                return true;
            case "camera-jitter":
                value = SignedRandom(beat, 32, name == "posx" ? 0 : 1) * readMod("vib", -1) * .02;
                return true;
            case "window-orbit":
                double angle = readMod("spinang", -1) * Math.PI / 180;
                value = name switch
                {
                    "tx2" => readMod("spinrad", -1) * Math.Cos(angle),
                    "ty2" => readMod("spinrad", -1) * .5625 * Math.Sin(angle) + readMod("siny", -1) * Math.Sin(beat * Math.PI * .5),
                    _ => SignedRandom(beat, 8, name == "tx3" ? 0 : 1) * readMod("vib", -1)
                };
                return true;
            case "camera-twist" when name is "posx" or "posy":
                value = SignedRandom(beat, 32, name == "posx" ? 0 : 1) * readMod(name == "posx" ? "vibx" : "viby", -1) * .02;
                return true;
            case "camera-twist" when name is not ("sina" or "flicker"):
                if (beat < N("twistTransitionBeat")) value = name switch
                {
                    "twx1" => .5 + .2 * Math.Sin(beat * .25),
                    "twx2" => .5 - .2 * Math.Sin(beat * .25),
                    "twy1" => .6 + .25 * Math.Cos(beat * .25),
                    _ => .6 - .25 * Math.Cos(beat * .25)
                };
                else value = name switch { "twx1" => .7, "twx2" => .3, "twy1" => .6 + .3 * Math.Cos(beat * .125), _ => .6 - .3 * Math.Cos(beat * .125) };
                return true;
            default:
                value = 0;
                return false;
        }
    }
}
