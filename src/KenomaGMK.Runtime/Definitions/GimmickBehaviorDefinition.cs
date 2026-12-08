using System.Text.Json;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>可组合的运行时行为组件配置。</summary>
public sealed class GimmickBehaviorDefinition
{
    public string Type { get; set; } = "";
    public Dictionary<string, string> Mods { get; set; } = [];
    public Dictionary<string, string> Sprites { get; set; } = [];
    public Dictionary<string, string[]> SpriteLists { get; set; } = [];
    public Dictionary<string, JsonElement> Parameters { get; set; } = [];

    public string Mod(string role) => Mods.TryGetValue(role, out var name) ? name : role;
    public string Sprite(string role) => Sprites.TryGetValue(role, out var name) ? name : role;
    public double Number(string name, double fallback) => Parameters.TryGetValue(name, out var value) ? value.GetDouble() : fallback;
    public bool Flag(string name, bool fallback = false) => Parameters.TryGetValue(name, out var value) ? value.GetBoolean() : fallback;
    public string Text(string name, string fallback) => Parameters.TryGetValue(name, out var value) ? value.GetString()! : fallback;
}

/// <summary>声明式回调路由操作。</summary>
public sealed class GimmickSignalDefinition
{
    public string Signal { get; set; } = "";
    public string Operation { get; set; } = "signal";
    public string? Target { get; set; }
    public double Lifetime { get; set; }
    public double? AbsoluteEnd { get; set; }
    public double? MinimumExclusive { get; set; }
    public double RandomScale { get; set; } = 256;
    public uint SeedMultiplier { get; set; } = 17;
    public uint SeedOffset { get; set; } = 9127;
}

/// <summary>以创建/销毁回调控制可见生命周期。</summary>
public sealed class GimmickLifecycleDefinition
{
    public bool Initial { get; set; } = true;
    public string[] Create { get; set; } = [];
    public string[] Destroy { get; set; } = [];
}

/// <summary>指定轨道、时段及阈值条件下选用的音符皮肤规则。</summary>
public sealed class GimmickSkinRule
{
    public string Skin { get; set; } = "normal";
    public string? Mod { get; set; }
    public double Threshold { get; set; } = .5;
    public double? Start { get; set; }
    public double? End { get; set; }
    public bool HideTimingBumpers { get; set; }
}

/// <summary>为已注册逐帧内核配置输入和作用拍区间。</summary>
public sealed class GimmickFunctionProgram
{
    public string Kernel { get; set; } = "";
    public string[] Inputs { get; set; } = [];
    public Dictionary<string, double> Parameters { get; set; } = [];
    public List<GimmickFunctionWindow> Windows { get; set; } = [];
}

/// <summary>限定逐帧函数可写入的拍区间及输出轨道。</summary>
public sealed class GimmickFunctionWindow
{
    public double Start { get; set; }
    public double End { get; set; }
    public string[] Outputs { get; set; } = [];
    public bool Toggle { get; set; }
}

/// <summary>对工程上下文 JSON 值进行匹配的条件。</summary>
public sealed class GimmickContextCondition
{
    public string Key { get; set; } = "";
    public JsonElement Value { get; set; }
    public bool Not { get; set; }
}

/// <summary>满足全部条件时应用到对象定义的 JSON 补丁。</summary>
public sealed class GimmickContextRule
{
    public List<GimmickContextCondition> All { get; set; } = [];
    public JsonElement Patch { get; set; }
}
