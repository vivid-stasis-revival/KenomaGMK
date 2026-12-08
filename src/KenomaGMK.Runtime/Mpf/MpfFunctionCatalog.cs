namespace KenomaGMK.Runtime.Mpf;

/// <summary>MPF 内建函数按职责划分的类别。</summary>
public enum MpfFunctionCategory
{
    Math,
    String,
    Array,
    Struct,
    Random,
    Easing,
    ModCommand,
    DebugLog,
    Judgment,
    Score,
    Input,
    GameVariable
}

/// <summary>调用函数所需的最低脚本风险等级（#RISK_LEVEL）。</summary>
public enum MpfRiskRequirement
{
    Safe,
    Risk,
    HighRisk
}

/// <summary>一条受支持 MPF 内建函数的能力与参数签名描述。</summary>
public sealed record MpfFunctionDescriptor(
    string Name,
    MpfFunctionCategory Category,
    int MinArgs,
    int MaxArgs,
    MpfRiskRequirement MinimumRisk = MpfRiskRequirement.Safe,
    bool InitOnly = false,
    bool ReadsSessionState = false,
    bool WritesSessionState = false);

/// <summary>MPF 固定语言注册表、参数能力约束与已知全局变量目录。</summary>
public static class MpfFunctionCatalog
{
    static readonly MpfFunctionDescriptor[] Entries =
    [
        new("sin", MpfFunctionCategory.Math, 1, 1),
        new("cos", MpfFunctionCategory.Math, 1, 1),
        new("tan", MpfFunctionCategory.Math, 1, 1),
        new("abs", MpfFunctionCategory.Math, 1, 1),
        new("floor", MpfFunctionCategory.Math, 1, 1),
        new("ceil", MpfFunctionCategory.Math, 1, 1),
        new("min", MpfFunctionCategory.Math, 2, 2),
        new("max", MpfFunctionCategory.Math, 2, 2),
        new("clamp", MpfFunctionCategory.Math, 3, 3),
        new("to_str", MpfFunctionCategory.String, 1, 1),
        new("str_cat", MpfFunctionCategory.String, 2, 2),
        new("array_create", MpfFunctionCategory.Array, 1, 1),
        new("array_sort", MpfFunctionCategory.Array, 2, 2),
        new("array_length", MpfFunctionCategory.Array, 1, 1),
        new("array_push", MpfFunctionCategory.Array, 2, 2),
        new("array_pop", MpfFunctionCategory.Array, 1, 1),
        new("array_insert", MpfFunctionCategory.Array, 3, 3),
        new("array_contains", MpfFunctionCategory.Array, 2, 2),
        new("random", MpfFunctionCategory.Random, 1, 1),
        new("irandom", MpfFunctionCategory.Random, 1, 1),
        new("random_set_seed", MpfFunctionCategory.Random, 1, 1),
        new("struct_create", MpfFunctionCategory.Struct, 0, 0),
        new("struct_get", MpfFunctionCategory.Struct, 2, 2),
        new("struct_set", MpfFunctionCategory.Struct, 3, 3),
        new("struct_exists", MpfFunctionCategory.Struct, 2, 2),
        new("struct_get_names", MpfFunctionCategory.Struct, 1, 1),
        new("ease", MpfFunctionCategory.Easing, 4, 4),
        new("register_mod", MpfFunctionCategory.ModCommand, 2, 2, InitOnly: true),
        new("set_mod_val", MpfFunctionCategory.ModCommand, 2, 3),
        new("set_mod_val_at", MpfFunctionCategory.ModCommand, 3, 4),
        new("get_mod_val", MpfFunctionCategory.ModCommand, 1, 2),
        new("tween_mod_val", MpfFunctionCategory.ModCommand, 5, 6),
        new("tween_mod_val_at", MpfFunctionCategory.ModCommand, 6, 7),
        new("call_callback_mod", MpfFunctionCategory.ModCommand, 4, 4),
        new("call_callback_mod_at", MpfFunctionCategory.ModCommand, 5, 5),
        new("write_log", MpfFunctionCategory.DebugLog, 1, 1),
        new("short_msg", MpfFunctionCategory.DebugLog, 1, 1),
        new("get_judge_cnt", MpfFunctionCategory.Judgment, 1, 1, ReadsSessionState: true),
        new("get_combo", MpfFunctionCategory.Judgment, 0, 0, ReadsSessionState: true),
        new("get_max_combo", MpfFunctionCategory.Judgment, 0, 0, ReadsSessionState: true),
        new("add_judge_cnt", MpfFunctionCategory.Judgment, 2, 3, MpfRiskRequirement.HighRisk, WritesSessionState: true),
        new("set_judge_timing", MpfFunctionCategory.Judgment, 2, 2, MpfRiskRequirement.HighRisk, WritesSessionState: true),
        new("reset_judge_timing", MpfFunctionCategory.Judgment, 0, 0, MpfRiskRequirement.HighRisk, WritesSessionState: true),
        new("get_score", MpfFunctionCategory.Score, 1, 1, ReadsSessionState: true),
        new("get_score_ex", MpfFunctionCategory.Score, 0, 0, ReadsSessionState: true),
        new("input_lane_check_pressed", MpfFunctionCategory.Input, 1, 1, ReadsSessionState: true),
        new("input_lane_check_released", MpfFunctionCategory.Input, 1, 1, ReadsSessionState: true),
        new("input_lane_check", MpfFunctionCategory.Input, 1, 1, ReadsSessionState: true),
        new("input_keyboard_check_key", MpfFunctionCategory.Input, 2, 2, ReadsSessionState: true),
        new("input_check_mouse", MpfFunctionCategory.Input, 2, 2, ReadsSessionState: true),
        new("mouse_wheel_up", MpfFunctionCategory.Input, 0, 0, ReadsSessionState: true),
        new("mouse_wheel_down", MpfFunctionCategory.Input, 0, 0, ReadsSessionState: true),
        new("get_mouse_pos", MpfFunctionCategory.Input, 0, 0, ReadsSessionState: true),
        new("get_game_var_global", MpfFunctionCategory.GameVariable, 1, 1, MpfRiskRequirement.Risk, ReadsSessionState: true),
        new("get_game_var_instance", MpfFunctionCategory.GameVariable, 3, 3, MpfRiskRequirement.Risk, ReadsSessionState: true),
    ];

    static readonly Dictionary<string, MpfFunctionDescriptor> ByName =
        Entries.ToDictionary(static d => d.Name, StringComparer.Ordinal);

    /// <summary>全部受支持的 MPF 内建函数描述表。</summary>
    public static IReadOnlyDictionary<string, MpfFunctionDescriptor> All => ByName;

    /// <summary>受支持的标准全局游戏变量名。</summary>
    public static IReadOnlyList<string> GlobalVariables { get; } = Array.AsReadOnly(new[]
    {
        "count_acrit", "count_crit", "count_great", "count_good", "count_miss",
        "count_early_crit", "count_late_crit", "count_early_great", "count_late_great",
        "count_early_good", "count_late_good", "count_early_miss", "count_late_miss",
        "earlynotes", "latenotes", "currentcombo", "maxcombo",
        "currentscore", "minusscore", "gamescore", "notevalue",
        "op_autoplay", "gamefps"
    });

    /// <summary>受支持的 cc 实例固定变量名（另有 mod_* 动态读取对应轨道）。</summary>
    public static IReadOnlyList<string> CcVariables { get; } = Array.AsReadOnly(new[]
    {
        "song_speed", "currentbeataccurate", "currentms", "cpos",
        "pace_total", "pace_amount", "sdisp_accscore", "sdisp_exscore", "timings"
    });

    /// <summary>检查函数名是否属于 MPF 支持的封闭语言集。</summary>
    public static bool IsSupported(string name) => ByName.ContainsKey(name);

    /// <summary>查找函数描述信息。</summary>
    public static bool TryGet(string name, out MpfFunctionDescriptor? descriptor) => ByName.TryGetValue(name, out descriptor);

    /// <summary>校验解析期的函数存在性、段落作用域（Init）和最低风险级别。</summary>
    public static string? SyntaxViolation(string name, string section, string risk)
    {
        if (!ByName.TryGetValue(name, out var descriptor))
            return "NameError: unknown function '" + name + "'.";
        if (descriptor.InitOnly && section != "::Init::")
            return "PermissionError: " + name + " is Init only.";
        if (descriptor.MinimumRisk == MpfRiskRequirement.HighRisk && risk is not ("HIGH_RISK" or "CRITICAL_RISK"))
            return "PermissionError: function '" + name + "' needs a higher RISK_LEVEL.";
        if (descriptor.MinimumRisk == MpfRiskRequirement.Risk && risk == "SAFE")
            return "PermissionError: function '" + name + "' needs RISK or higher RISK_LEVEL.";
        return null;
    }
}
