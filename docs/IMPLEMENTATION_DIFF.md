# 实现差异与合并状态

|模块|KG 实现|NVS 实现|行为差异|最终合并方案或当前验证条件|
|---|---|---|---|---|
|谱面|VsbReader、VscReader、VsmReader|VsbChartReader、TextChartReader|运行时投影和可回溯原始记录的信息量不同|保留原始块顺序、末块激活语义及扩展参数。见 CORE_AUDIT.md|
|缓动|Easings.Eval|NoteMotionTimeline.Ease|命名格式夹取，二进制编号允许外推及未知编号|同一库提供按格式定义的入口|
|脚本语言|MpfScriptLanguage|直接链接 KG 文件|两者使用同一个解释器；函数分派包含宿主行为|Runtime 提供 AST、预算和公共内建函数|
|MPF 生命周期|MpfScriptTimeline 预采样|LiveMpf 读取当前输入|拖动预览不能再次提交判定；随机、延迟和窗口需重建|MpfPlayback、MpfSchedule 与 MpfModCommands 已接入真实宿主，副作用由宿主适配器处理|
|Proxy|ProxyGeometry.Sample|NativeEffectTimeline.Proxy|裁剪相同，旋转、透视及模式分支有差异|共享裁剪，余下矩阵须对比有方向的端点与画面|
|Surface/Shader|GpuDevice、MobileShaderPack|GpuRenderer、windowShaderTarget|包格式、绑定、所有权及反馈资源不同|已共享 Proxy 的跨后端离线程序、管线缓存与 Texture/Surface 分配，并保留 KG 特殊包格式|
|音符运动|RustNoteBridge 与托管公式|NoteMotionTimeline.Position|各宿主计算音符时间差、偏移和速度的入口不同|Native 批次接受已归一化参数；NVS 位置入口已调用公共 NoteMovement；整批 Rust 运动由 KG 桥接器调用|
|Sequence、RoomFX|NativeSequenceRenderer、RoomFxState|NativeEffectTimeline.Sequence、RoomEffects|N7 背景角色需要独立低分辨率目标与着色后 tint|保留宿主路径直到通过同资源 Golden Frame|
|音频|预览运输与音频解码|实时游玩与判定|seek 和重建不能重复提交音频|宿主负责播放；完整事件适配仍待实现|

剧情文字与立绘另按调用点核对。KG NativeStoryState 与 NVS 同名实现使用相同时间窗、TextDrawer 最后一个词的前看偏差和 32 位视觉散列。两端对同一 IStorySequence 使用公共重放器，宿主提供文本测宽、玩家名和进度。PortraitScene 以秒接收有序动作；NVS 适配处把 CueTime 的毫秒换成秒。KG 自带的阅读时长估计与 NVS 确认键时序继续由各自的呈现策略处理。缺少 Sprite/Id 的创建动作按 NVS 跳过，尚需原版异常谱验证。

RoomVisibility 接受初始可见性、逻辑层名、非基础 FX 开关、颜色控制和 mod 读取器。NVS 的严格 0.5 边界与 KG 的 1e-9 舍入容差显式保留。GlowPasses 使用调用方精度，NVS 继续以 float 注册参数，KG 使用 double；共同维护按遍数开根、交替符号及 8 位强度向下取整。NVS 的 glow shader 原来固定除以 320×180；补丁按当前输入纹理的实际尺寸取 texel，对应 KG 79b6bcf。

原版 GimmickScalar 与 NativeScalar 均借用公共 ScalarExpression。KG 提供可按偏移时刻访问的轨道和参数分量，NVS 使用当前帧轨道并在没有原生资源控制器处理参数时返回 NaN。求值依次执行波形、倍率、乘法、取整、限幅与取余。NVS 保留先合并难度倍率的浮点分组。DrawingTween 共享逐声明覆盖。取消方向及抑制区间通过原版 Create 和新旧宿主夹具确认，见 BUGFIX_INVENTORY.md。

|模块|KG 实现|NVS 实现|行为差异|最终合并方案|
|---|---|---|---|---|
|普通音符与长押几何|NoteSkin、PartialSkinBlend|DrawRhythmField|像素级旋转补正与首尾帽角色曾有差异；KG 需 CPU 裁 UV，NVS 保留整体拉伸|SpriteAnchor、HoldGeometry 共用，分帽按原 GML 验证|
|自定义图像与房间层区间|SceneRenderer.Resources、NativeGimmickRenderer.RoomLayers|NativeEffectScreen、Canvas|图像四角同源，三角形提交顺序与房间深度边界不同；优先级切点相对音符的时机有差异|LayerRange、ImageQuad 共用；绘制通道和保留的差异见 GRAPHICS_AUDIT|
