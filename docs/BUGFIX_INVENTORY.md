# 已识别的修复与待验证行为

|Bug / 行为差异|来源|涉及文件|验证依据|回归测试|迁移状态|
|---|---|---|---|---|---|
|确认修复：默认裁剪十进制与 float32 两种精确表示|KG 983dacd、NVS 工作树|ProxyGeometry、NativeEffectTimeline|两端源代码精确比较，epsilon 会改变邻近自定义值|tests/Graphics|已提取|
|确认修复：长谱耗尽 MPF 总指令预算|KG、NVS 链接源码|MpfScriptLanguage.Context|AdvanceTick 仅时间前进时补充；同 tick 有上限|tests/Runtime/MpfLanguageChecks.cs|已提取|
|确认修复：源纹理尺寸决定 glow 偏移|KG 79b6bcf|渲染 glow 调用|Git 提交和变更|Graphics 半径与量化测试；组合 GPU 快照，特定双分辨率回归待补|共享 pass 参数，NVS GLSL/MSL 已改为输入纹理尺寸|
|确认修复：固定 HUD alpha 继承条件|NVS|NativeRenderPolicy|V3-COMPARISON-CORRECTIONS.md 对照原版 Draw 事件|仍需 EO 与 Self 对照|未迁移|
|确认修复：Plaudite 条件回退到 TrueEnding|NVS|NativeEffectContext、ApplySequenceWrites|源项目 619.052 秒状态记录|待复跑并捕获图像|未迁移|
|功能差异：命名缓动与未知二进制 ID|KG、NVS|Easings、NoteMotionTimeline|夹取与异常策略逐项检查|tests/Core|已提取|
|宿主行为：回退时保留已提交判定|NVS|LiveMpf.lastProcessedTick|游玩状态与重放时钟分离|tests/Runtime/MpfPlaybackChecks.cs|两宿主已接入；NVS 真会话检验前向 seek、回退、恢复及窗口重建|
|疑似对照数据错误：Crimson 快照时间|NVS 对照记录|KG Transport.Seek、Session.Report|请求时刻超出旧 base 音频长度|须用 Scarlet 正确音频重捕获|旧图不作为 golden|
|确认修复：Surface 扩容失败后旧资源失效|NVS 先释放后建立的分配路径与 KG 先建立后替换对照|Texture2D、SurfaceGroup、GpuRenderer.Composite|对第 N 次分配注入失败，检查候选释放和原组仍可用|tests/Graphics|已接入并复测 GPU|
|确认修复：音乐控制感叹号别名与同拍顺序|KG 771c53e|ChartPlaybackMap、ChartPlaybackRoute|核对事件名、倍速乘数、跳转和诊断源码|tests/Core/MusicChecks.cs，KG 诊断|两宿主已接入|
|已知源测试问题：编辑器备份历史目录迁移|KG|ProjectBackups、Regression/IssueFixes.cs|原始代码和迁移后副本都在旧 .kuroaki/backup 断言失败，现实现写入 ProjectHistory|两份隔离副本将用户数据定向到临时目录，得相同异常|编辑器业务留在 KG；其余独立回归另行执行|
|确认修复。NVS 在含逗号的合法 VSC 注释行上抛 FormatException|KG ReusableObject 的真实谱面及 NVS 工作树|TextChartReader.Load、Core/Parsing/VscReader.cs|原始与迁移宿主对照，单独加载相同字节从异常恢复为 14 个音符|NVS GameplayChecks 的文本 VSC 注释、原始字节、同刻顺序与错误边界用例|公共数据行识别已接入；该样本附带 VSM 的 emit_pulse 仍超出 NVS 扩展注册范围|

## 原版音符几何与渲染补正

|Bug / 行为差异|来源|涉及文件|验证依据|回归测试|迁移状态|
|---|---|---|---|---|---|
|已确认。KG 分帽皮肤将 hold_start 放在较小 Y，按住时也错用 start|KG 普通长押路径；NVS 与原 GML 一致|NoteSkin.cs、NoteSkinProfile.cs、RhythmScreen.cs、NotesExact/manifest.json|原 Draw_0 的上下绘制顺序、皮肤源精灵名与实际 PNG 角像素|NoteGeometryChecks、check_kg_hold_caps.py。未按住 8 个角像素及按住 4 个角像素符合源图|共用 HoldGeometry，修正 KG 端帽与遮盖顺序|
|边界差异。KG 横向原点补正使用两次取模的单精度表达式|KG 与原 Draw 的角度分组不同|NoteSkin.cs、NativeGimmickRenderer.PartialSkinBlend.cs、RhythmScreen.cs|本地 gml_Object_obj_note_rendering_Draw_0.gml 的旋转条件和临界角反例|NoteGeometryChecks 中 90 度附近的下一可表示值、负角、整圈|共用 SpriteAnchor，保留原版求余和加法顺序|

## 原版回调和 VSC 注释

|Bug / 行为差异|来源|涉及文件|验证依据|回归测试|迁移状态|
|---|---|---|---|---|---|
|已确认：NVS 把“销毁 → 实例”按相反方向查找，同拍重新创建时保留两个 endblip|KG 和 NVS 声明，原版 Libertia/Supernova Create|GimmickDrawScheduler、NativeEffectTimeline.Callbacks、CallbackCancellation|原版 sg_endblip_destroy 销毁已有 o_sg_endblip；旧 NVS 的“生成、销毁、再生成”夹具实际得到 2 个，迁移后为 1|宿主 EffectChecks 和 KG NativeStoryBehavior|共用销毁方向与同刻顺序|
|已确认：NVS 以绘制时刻决定 Astellion 火花是否生成|原版 Astellion Create 在 sides 触发时检查起始毫秒|NativeEffectTimeline.Callbacks.AppendCallbackSprites|99.9 秒触发后在 100.05 秒仍应有两颗；132.35 秒触发后在 132.45 秒应无火花。旧 NVS 分别为 0 和 2，修正后为 2 和 0|宿主 EffectChecks|已修正 NVS，KG 已按触发时刻检查|
|已确认：NVS 把合法且含逗号的 VSC 注释解析为浮点时刻|KG Samples 和 NVS TextChartReader|公共文本记录读取器、NVS GameplayChecks|现存 ReusableObject 的单个 VSC 保留源字节并读出 14 个音符；该工程的 emit_pulse 仍需对应对象定义|宿主 GameplayChecks，实际文本语料|已接入|
