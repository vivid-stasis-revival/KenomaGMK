using KenomaGMK.Runtime.Definitions;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>纯 CPU 的绘制调度结果，可在无 SDL/GPU 的测试中检查生命周期和图层顺序。</summary>
public sealed record GimmickDrawCommand(GimmickDrawing Drawing, double Age, int EventIndex);
