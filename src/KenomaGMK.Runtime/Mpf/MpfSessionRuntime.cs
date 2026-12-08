using System.Globalization;
using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Mpf;

/// <summary>MPF 按键及轨道输入检查模式。</summary>
public enum MpfInputState
{
    Held,
    Pressed,
    Released
}

/// <summary>
/// 宿主向公共 MPF 运行时提供的最小状态适配器：只提供玩家输入、判定/计分状态、曲速及日志输出，
/// 不必重复实现参数解析、全局变量表、cc 时钟变量和常见校验逻辑。
/// </summary>
public interface IMpfSessionAdapter
{
    double GetJudgmentCount(int kind);
    double GetEarlyCount(int kind);
    double GetLateCount(int kind);
    double Combo { get; }
    double MaxCombo { get; }
    double Score { get; }
    double MinusScore { get; }
    double ExScore { get; }
    double AccuracySum { get; }
    double TotalJudgeCount { get; }
    double NoteValue { get; }
    bool Autoplay { get; }
    double GameFps { get; }
    IReadOnlyList<double> TimingWindows { get; }
    double SongSpeedAt(double seconds);

    void AddJudgmentCount(int kind, double delta, bool extraFlag, bool allowExternalEffects);
    void SetTimingWindow(int kind, double ms);
    void ResetTimingWindows();

    bool CheckLane(int lane, MpfInputState state);
    bool CheckKeyboardKey(int device, int key);
    bool CheckMouseButton(int device, int button);
    bool CheckMouseWheelUp();
    bool CheckMouseWheelDown();
    (double X, double Y) GetMousePosition();

    void WriteLog(string script, string function, string formattedMessage, bool allowExternalEffects);
    void NotifySessionStateAccessed(string script, string function) { }
    void NotifyInputAccessed(string script, string function) { }
    bool TryInvokeCustom(string script, MpfFrame frame, MpfScriptLanguage.Context context, string function, object?[] args, out object? result)
    {
        result = null;
        return false;
    }
}

/// <summary>无需自己实现 Invoke 字符串分派器的现代化 MPF 宿主接口。</summary>
public interface IMpfSessionHost
{
    IBeatClock Clock { get; }
    int ProxyCount { get; }
    MpfSchedule Schedule { get; }
    IMpfSessionAdapter Session { get; }
    bool QueueSetAtByBeat { get; }
    void BeginPhase(MpfFrame frame) { }
    double ReadMod(string name, int proxy, double seconds, MpfFrame frame);
    void WriteMod(string name, int proxy, double value, double? tweenRegistered);
    void ExtendEnd(double seconds);
    void AfterScheduleAdvance(MpfFrame frame) { }
    void ResetSimulation();
    void ReportError(string script, MpfFrame frame, Exception error);
}

/// <summary>在预览或离线模拟中由脚本共同维护的共享判定与计分状态。</summary>
public sealed class MpfOfflineGameState(double noteValue)
{
    readonly double[] early = new double[5], late = new double[5];
    public double Combo { get; private set; }
    public double MaxCombo { get; private set; }
    public double AccuracySum { get; private set; }
    public double XAccuracySum { get; private set; }
    public double Count { get; private set; }
    public double NoteValue { get; } = noteValue;
    public double[] Timings { get; private set; } = [35, 70, 110, 150, 200];

    public double Judge(int kind) => early[kind] + late[kind];
    public double Early(int kind) => early[kind];
    public double Late(int kind) => late[kind];
    public double Score => (Judge(0) * 1.01 + Judge(1) + Judge(2) * .75 + Judge(3) * .5) * NoteValue;
    public double MinusScore => 1010000 - (Judge(1) * .01 + Judge(2) * .26 + Judge(3) * .51 + Judge(4) * 1.01) * NoteValue;
    public double ExScore => Judge(0) * 3 + Judge(1) * 2 + Judge(2);

    public void Add(int kind, double count, bool isEarly)
    {
        (isEarly && kind != 0 ? early : late)[kind] += count;
        if (kind == 4) Combo = count > 0 ? 0 : Math.Max(0, Combo - count);
        else if (kind != 3) Combo = Math.Max(0, Combo + count);
        MaxCombo = Math.Max(MaxCombo, Combo);
        double accuracy = kind switch { 0 or 1 => 100, 2 => 75, 3 => 50, _ => 0 };
        AccuracySum += accuracy * count;
        XAccuracySum += (kind == 0 ? 100 : accuracy / 1.01) * count;
        Count += count;
    }

    public void ResetTimings() => Timings = [35, 70, 110, 150, 200];

    public object Global(string name) => name switch
    {
        "count_acrit" => Judge(0),
        "count_crit" => Judge(1),
        "count_great" => Judge(2),
        "count_good" => Judge(3),
        "count_miss" => Judge(4),
        "count_early_crit" => early[1],
        "count_late_crit" => late[1],
        "count_early_great" => early[2],
        "count_late_great" => late[2],
        "count_early_good" => early[3],
        "count_late_good" => late[3],
        "count_early_miss" => early[4],
        "count_late_miss" => late[4],
        "earlynotes" => early[1] + early[2] + early[3],
        "latenotes" => late[1] + late[2] + late[3],
        "currentcombo" => Combo,
        "maxcombo" => MaxCombo,
        "currentscore" => Score,
        "minusscore" => MinusScore,
        "gamescore" => ExScore,
        "notevalue" => NoteValue,
        "op_autoplay" => 0d,
        "gamefps" => 60d,
        _ => throw new NotSupportedException("MPF offline preview has no global game variable '" + name + "'.")
    };
}

/// <summary>在 KenomaGMK 内统一执行与宿主状态相关的通用 MPF 函数、参数校验与实例/全局变量分派。</summary>
public static class MpfCommonDispatch
{
    internal static double Num(object? value) => value is double d && double.IsFinite(d)
        ? d : throw new InvalidDataException("TypeError: numeric argument required.");

    internal static string Name(object? value) => value is string s && s.Length is > 0 and <= 128
        ? s : throw new InvalidDataException("TypeError: nonempty string argument required.");

    internal static void Count(string name, object?[] args, int min, int max)
    {
        if (args.Length < min || args.Length > max)
            throw new InvalidDataException("TypeError: " + name + " expects " + min + (min == max ? "" : ".." + max) + " arguments.");
    }

    static int JudgeKind(object? value)
    {
        double kind = Num(value);
        if (Math.Truncate(kind) != kind || kind is < 0 or > 4)
            throw new InvalidDataException("IndexError: judgment type must be 0..4.");
        return (int)kind;
    }

    static void InputIndex(object? value, int max)
    {
        double n = Num(value);
        if (n != Math.Truncate(n) || n < 0 || n > max)
            throw new InvalidDataException("IndexError: input argument out of range.");
    }

    static string Format(object? arg) =>
        arg is double number ? number.ToString("G", CultureInfo.InvariantCulture) : arg?.ToString() ?? "undefined";

    /// <summary>先走 MpfModCommands，再由公共层完成校验后分派至 <paramref name="adapter"/>。</summary>
    public static object? Invoke(string script, MpfFrame frame, MpfScriptLanguage.Context context,
        IMpfSessionAdapter adapter, MpfModCommands commands, Func<string, int, double, double> readMod,
        string function, object?[] args)
    {
        if (commands.TryInvoke(function, args, frame, out double modResult)) return modResult;
        switch (function)
        {
            case "write_log":
            case "short_msg":
                Count(function, args, 1, 1);
                adapter.WriteLog(script, function, Format(args[0]), frame.AllowExternalEffects);
                return 0d;
            case "get_judge_cnt":
                {
                    Count(function, args, 1, 1);
                    int kind = JudgeKind(args[0]);
                    adapter.NotifySessionStateAccessed(script, function);
                    return adapter.GetJudgmentCount(kind);
                }
            case "get_combo":
            case "get_max_combo":
            case "get_score_ex":
                Count(function, args, 0, 0);
                adapter.NotifySessionStateAccessed(script, function);
                return function == "get_combo" ? adapter.Combo
                    : function == "get_max_combo" ? adapter.MaxCombo
                    : adapter.ExScore;
            case "get_score":
                Count(function, args, 1, 1);
                adapter.NotifySessionStateAccessed(script, function);
                return Num(args[0]) != 0 ? adapter.MinusScore : adapter.Score;
            case "add_judge_cnt":
                {
                    Count(function, args, 2, 3);
                    int kind = JudgeKind(args[0]);
                    double count = Num(args[1]);
                    if (count != Math.Floor(count)) throw new InvalidDataException("ValueError: judge count must be an integer.");
                    bool extra = args.Length > 2 && Num(args[2]) != 0;
                    adapter.NotifySessionStateAccessed(script, function);
                    adapter.AddJudgmentCount(kind, count, extra, frame.AllowExternalEffects);
                    return 0d;
                }
            case "set_judge_timing":
                {
                    Count(function, args, 2, 2);
                    int kind = JudgeKind(args[0]);
                    double ms = Num(args[1]);
                    adapter.SetTimingWindow(kind, ms);
                    adapter.NotifySessionStateAccessed(script, function);
                    return 0d;
                }
            case "reset_judge_timing":
                Count(function, args, 0, 0);
                adapter.ResetTimingWindows();
                adapter.NotifySessionStateAccessed(script, function);
                return 0d;
            case "input_lane_check_pressed":
            case "input_lane_check_released":
            case "input_lane_check":
                {
                    Count(function, args, 1, 1);
                    InputIndex(args[0], 6);
                    int lane = (int)Num(args[0]);
                    adapter.NotifyInputAccessed(script, function);
                    MpfInputState state = function switch
                    {
                        "input_lane_check_pressed" => MpfInputState.Pressed,
                        "input_lane_check_released" => MpfInputState.Released,
                        _ => MpfInputState.Held
                    };
                    return adapter.CheckLane(lane, state) ? 1d : 0d;
                }
            case "input_keyboard_check_key":
                Count(function, args, 2, 2);
                InputIndex(args[0], 2);
                InputIndex(args[1], 255);
                adapter.NotifyInputAccessed(script, function);
                return adapter.CheckKeyboardKey((int)Num(args[0]), (int)Num(args[1])) ? 1d : 0d;
            case "input_check_mouse":
                Count(function, args, 2, 2);
                InputIndex(args[0], 2);
                InputIndex(args[1], 3);
                adapter.NotifyInputAccessed(script, function);
                return adapter.CheckMouseButton((int)Num(args[0]), (int)Num(args[1])) ? 1d : 0d;
            case "mouse_wheel_up":
            case "mouse_wheel_down":
                Count(function, args, 0, 0);
                adapter.NotifyInputAccessed(script, function);
                bool wheel = function == "mouse_wheel_up" ? adapter.CheckMouseWheelUp() : adapter.CheckMouseWheelDown();
                return wheel ? 1d : 0d;
            case "get_mouse_pos":
                Count(function, args, 0, 0);
                adapter.NotifyInputAccessed(script, function);
                context.Allocate(2);
                var (x, y) = adapter.GetMousePosition();
                return new List<object?> { x, y };
            case "get_game_var_global":
                Count(function, args, 1, 1);
                adapter.NotifySessionStateAccessed(script, function);
                return ResolveGlobal(adapter, Name(args[0]));
            case "get_game_var_instance":
                {
                    Count(function, args, 3, 3);
                    string instance = Name(args[0]), variable = Name(args[1]);
                    if (instance != "cc" || Num(args[2]) != 0)
                        throw new NotSupportedException("MPF offline preview has no instance '" + instance + "'.");
                    if (variable.StartsWith("mod_", StringComparison.Ordinal))
                        return readMod(variable[4..], -1, frame.Seconds);
                    switch (variable)
                    {
                        case "song_speed": return adapter.SongSpeedAt((frame.Tick - 1) / 60.0);
                        case "currentbeataccurate": return frame.Beat;
                        case "currentms": return frame.Seconds * 1000;
                        case "cpos": return frame.Seconds;
                    }
                    adapter.NotifySessionStateAccessed(script, function);
                    switch (variable)
                    {
                        case "pace_total": return adapter.AccuracySum;
                        case "pace_amount": return adapter.TotalJudgeCount;
                        case "sdisp_accscore": return adapter.Score;
                        case "sdisp_exscore": return adapter.ExScore;
                        case "timings":
                            var windows = adapter.TimingWindows;
                            context.Allocate(windows.Count);
                            return windows.Select(static v => (object?)v).ToList();
                        default:
                            throw new NotSupportedException("MPF offline preview has no cc variable '" + variable + "'.");
                    }
                }
            default:
                if (adapter.TryInvokeCustom(script, frame, context, function, args, out object? custom))
                    return custom;
                throw new InvalidDataException("NameError: unknown MPF function '" + function + "'.");
        }
    }

    static object ResolveGlobal(IMpfSessionAdapter adapter, string name) => name switch
    {
        "count_acrit" => adapter.GetJudgmentCount(0),
        "count_crit" => adapter.GetJudgmentCount(1),
        "count_great" => adapter.GetJudgmentCount(2),
        "count_good" => adapter.GetJudgmentCount(3),
        "count_miss" => adapter.GetJudgmentCount(4),
        "count_early_crit" => adapter.GetEarlyCount(1),
        "count_late_crit" => adapter.GetLateCount(1),
        "count_early_great" => adapter.GetEarlyCount(2),
        "count_late_great" => adapter.GetLateCount(2),
        "count_early_good" => adapter.GetEarlyCount(3),
        "count_late_good" => adapter.GetLateCount(3),
        "count_early_miss" => adapter.GetEarlyCount(4),
        "count_late_miss" => adapter.GetLateCount(4),
        "earlynotes" => adapter.GetEarlyCount(1) + adapter.GetEarlyCount(2) + adapter.GetEarlyCount(3),
        "latenotes" => adapter.GetLateCount(1) + adapter.GetLateCount(2) + adapter.GetLateCount(3),
        "currentcombo" => adapter.Combo,
        "maxcombo" => adapter.MaxCombo,
        "currentscore" => adapter.Score,
        "minusscore" => adapter.MinusScore,
        "gamescore" => adapter.ExScore,
        "notevalue" => adapter.NoteValue,
        "op_autoplay" => adapter.Autoplay ? 1d : 0d,
        "gamefps" => adapter.GameFps,
        _ => throw new NotSupportedException("MPF offline preview has no global game variable '" + name + "'.")
    };
}
