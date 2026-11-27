# MPF 执行边界

ReVS 的 integrations/KuroakiRuntime.props 直接编译 KG src/Core/Timing/MpfScriptLanguage.cs，并引用同一目录树下的 KG DLL。两方在此处使用相同的解析器与 AST 解释器。可先按类型提取这一单元，保持调用约定并移植 MpfLanguageChecks；语言解析器本身无需 SDL、资源或 Session。

KG 的 MpfScriptTimeline 以 60 Hz 驱动脚本，写入可回放轨道，优先队列按时间与注册顺序取出延迟指令。MpfPreviewGameState 在离线模拟中跨脚本共享计分与判定窗口。MpfScriptSources 从 cmpf 目录选择文件，保留 SaveCopy 前的原曲身份，并限制候选数量。历史 771c53e 涉及预览与音乐控制别名，e98d848 将检查与私有素材分离。

ReVS 的 CustomGimmickPlayback 暂存并清空 Chart.PerFrame 后构造 KG Timeline，再恢复区间并单独创建 LiveMpf。LiveMpf.Advance 按秒转换为 60 Hz tick，回退时重建脚本，lastProcessedTick 门控 AddMpfJudgment，窗口修改与画面重算遵循各自路径。直接切换到预采样轨道会丢失游玩输入和判定。回退期间窗口重设及多个重叠区间需独立用真实宿主比对。工作树中的该文件没有路径提交历史可作版本对照。

KG rust/kg-native-core 的 source_ffi 导出谱面、BPM 数据包和配对释放入口，timeline_runtime 导出轨道创建、批量求值与释放，lib.rs 导出 motion 批处理。audio.rs 导出音频解码，两方的音频播放策略仍属于宿主。MPF AST 在托管端执行。已迁入语言解析、AST、数值与容器内建函数、60 Hz 区间驱动和重建。两方 Invoke 中从 ArrayArg 到 struct_get_names 的代码块逐字相同，新的 MpfBuiltins 在 AST 调用点分派这些函数。其余调用交由 IMpfHost。MpfPlayback 按开放区间驱动 Init/Main/Finish，Seek 时仍重建模拟状态，AllowExternalEffects 保护已消费时间段的外部事件。接入补丁保留两端的计分/输入代理，并共享 tick 推进、基础轨道、延迟队列及播放实例的 RNG。离线与实时各七个状态检查通过，两个本地谱面集 MPFOnlyTest 和 MPFProxyDemo 的 32 个脚本完成解析。该语料未随仓库分发。NVS 的 GameplayChecks 新增实测覆盖真实 RhythmSession 的判定累计、前向拖动与回退恢复。本节 MPF 测试核对 CPU 轨道与命令。GPU 验证证据见 GRAPHICS_AUDIT.md。

KG 的 Timeline.Evaluation 在首次 Callback 之前返回 From，使用下界与上界严格排除首次完成时刻的重启。NVS 的 NativeEffectTimeline.Callbacks 在 Step 中从已处理事件取重启点，两个宿主都允许覆盖首次完成时刻的轨道生效。公共 CallbackFade 保留固定完成时刻，支持排序索引与已消费事件两种输入。求值无副作用，缓动曲线由各自调用端映射。资源包与房间条件仍由调用端先检查。


## 本机验证

在两个独立的宿主副本中用 ProjectReference 编译，KG 的 --mpf-test 七组诊断共 185 项通过。NVS 导入公共引用后，GameplayChecks 的原有 118 项与新增的显式 Seek 用例通过；EffectChecks 检查 274 张含 Mod 的真实谱面、29 个对象及 35 项夹具断言。EffectChecks 只验证帧描述和指定属性。

以 MPFOnlyTest 和 MPFProxyDemo 的 32 个脚本作热解析基准。将每个文件提前读入内存，按路径序排序。Release、macOS ARM64、.NET 8.0.22、关闭分层编译；基线直接编译 KG 的 MpfScriptLanguage.cs，迁移版引用 KenomaGMK.Runtime。每轮顺序解析全部文件 100 遍，先预热一轮，再连续测七轮。每轮 3200 次解析的中位耗时分别为 41.001 ms、39.782 ms，线程分配均为 130268840 字节。这些数值只覆盖解析，不含 I/O、脚本执行与渲染。

真实语料另用相同的 NVS RhythmSession、CustomGimmickPlayback 入口对照。对原始与已接入副本在初次对照中分别传入同一 KG DLL、基准 BPM 120、滚速 5、零偏移、无输入，使用 C# 基础轨道回退。在 MPFSmokeTest、MPFFullTest 和 MPFProxyDemo 各跑 80 秒，按 0.25 秒采样，经过的逻辑 tick 全部执行。963 个样本中累计比较 12672 个按脚本名及代理号排序的写值；回调列表、运行诊断和判定总数也在序列化结果中。两个 JSON 均为 582900 字节，SHA-256 均为 3af877c0db521ef7fa3010774166f5bec18d0f32ea7b77f35532a0dc83ec23ac。三曲在本协议下的诊断为空，均无判定事件；Seek 的判定门控另用 GameplayChecks 合成谱验证。

复现时分别构建 tools/mpf-parity/MpfParity.csproj，两次均用 -p:HostRoot 指定相应 NVS 根目录。仅原版探针需要 -p:KuroakiRuntimeDir 指定原 KG 构建目录。对接入版额外传入 -p:Merged=true。分别运行生成的探针，第一个参数是输出 JSON，后面依序为三张 ENCORE.vsc 的路径，然后用 cmp 对照输出。此探针跟随 NVS 的诊断工程直接编译其内部宿主调用点，属于独立测试工具。引擎与解决方案构建不引用它。

## 延迟写入与渐变

KG 原先把按拍的 set 取出后按注册序号重新排序，活跃 tween 也按注册序号。NVS 将 set 与 callback 以秒排入同一个队列，按计划时间、注册序号触发，活跃 tween 按激活先后写入。这会影响同 tick 跨过多个事件或提前登记未来 tween 的冲突结果。KG 的十万项限制按整次预览采样累计，NVS 按未完成项计。MpfSchedule 的按拍和按秒 API、MpfWriteOrder 及预算参数保留这些条件。所有时间转换仍在调用点使用开始拍的 BPM。

两份 -mpf-schedules.patch 移除各宿主原来的队列和 tween 循环。NVS 由结构化回调接收器写回 NativeEffectEvent；KG 的旧预览明确拒绝需要实机状态的 call_callback_mod，宿主补丁保留该诊断。引擎回调队列可独立在模拟模式驱动。加入调度器后再次运行两端诊断、八项调度检查和三首歌曲差分，输出摘要与前述记录一致。

## 图片与公共内建函数

KG CustomImages.At 原本是图片姿态计算的维护位置，NVS 的 CustomGimmickPlayback.ImageFrames 直接调用 KG DLL 的这个入口。NVS 首先遍历所有全局脚本写入，对每个键求值，再将覆盖字典交给 KG。现在两个补丁均调用 Graphics.Scene.CustomImagePose，按图片需要读取轨道。KG 保留可选覆盖字典的优先级，NVS 的读取器直接向 LiveMpf.Get 查询。NoteMotion 与 VSP 元数据仍由宿主适配。用 --images 模式比较 1atest 与 ftsls 的 ENCORE.vsc，在 642 个采样点共收集 1379 个可见图像，六个矩阵系数、帧及颜色等序列化结果相同，SHA-256 为 fd61be083a8095264462f0fd4d142627453e9f83e39df3d9f9243158e8c4a637。此检查覆盖 CPU 端帧命令。

random、irandom、random_set_seed 与 ease 的调用、参数检查和计算已迁入公共内建函数。随机序列按播放实例共享，回退重新设种，脚本变量刷新保留当前序列。KG 的首次随机调用诊断通过构造参数接收，在原位置记录。两宿主的判定/设备输入仍由各自适配器实现，KG 采样数据与 NVS 玩家当前输入具有不同含义。

## 旧 KG 程序集的调用链与最终脱离验证

以下是迁出时用中间构建 NullifiedVS.dll 的 TypeRef / MemberRef 元数据追踪的调用链。表中列出的依赖已从最终 NVS 桌面构建移除。

| NVS 入口 | 使用的 KG 类型与成员 | 替换前必须保留的行为 |
| --- | --- | --- |
| NativeEffectTimeline(session) → CustomGimmickPlayback(session) | SongFiles.Open/Config → ViewerProject，VsbReader.Load/VscReader.Load、VsmReader.ReplaceMods → Chart | KG 歌曲选择身份、替代 VSM 和项目选项；与公共解析器之间需要转移共享模型，避免重复读取 |
| CustomGimmickPlayback(...) → Timeline 构造 | Chart.PerFrame、Chart.Duration、Timeline、GameFxProfile、NativeGimmickProfile | 初始化时抑制 KG 的离线 MPF，避免对同一谱重复执行；可选 FX/Profile 参数类型也出现在调用签名 |
| NativeEffectTimeline.Evaluate → custom.Mpf.Get；LiveMpf 调度 | Timeline.Get、Timeline.Tracks、Timeline.Segment、Timeline.Bpm、BpmMap、Chart.Proxies/PerFrame/Diagnostics、FrameEvent、Diagnostic、SongFiles.Difficulty | 轨道注册顺序、代理数和 MPF 写入与原生轨道的覆盖关系，拍/秒换算及脚本源定位 |
| NativeEffectTimeline.Evaluate、CustomGimmickPlayback.Decorations | Timeline.Callbacks、Timeline.Callback、Timeline.CustomSkinChangeEnabled、PartialSkinBlendState.At、PartialSkinBlendState.State、CustomStarTimeline.At 与 Pose | 回调历史、蒙版和背景粒子、部分换肤轨道，决定 HUD 与游戏场景的帧内容 |
| CustomGimmickPlayback.ImageFrames → CustomImagePose | CustomImages.Load、CustomImages.Items、Item、Asset、NoteMotion.X/Y | 图片加载与可见性、尺寸、资源路径；共享姿态求值仍需提供与谱面速度一致的 NoteMotion 坐标 |
| CustomGimmickPlayback.DrawText | CustomText.Load、CustomText.Tracks、CustomText.Track.At 与 Id | 源 cue、分拍查找以及旧格式空 ID 语义；NVS 现有布局补丁单独处理字体与绘制 |
| NativeEffectTimeline.SongRateAt/Evaluate → custom.Music | ChartPlaybackMap 构造、ChartPlaybackMap.Controls、Control.Target/Time、RateAt | 对 Gimmick 速率和跳转命令采样并由宿主执行 |

KG 的 Timeline 仍负责含原版对象定义的轨道、约束、粒子和编辑器功能；无原版定义的 obj_custom_gimmick 事件采用 Runtime.Timeline.CustomTimeline 编译。NVS 改由同一编译器直接驱动 CustomGimmickPlayback，图像使用 VspImages、CustomImagePose 与 NoteMovement，文本使用 TextCues，音乐使用 ChartPlaybackMap，判定与设备输入保留在 NVS 适配器。NVS 的自制分支此前构建却未读取 KG 的离线环境粒子几何；NVS 在自己的绘制流程中推进现场粒子。

NVS 完整 Debug 构建已在不传 KuroakiRuntimeDir 的独立副本成功。NullifiedVS.dll 的元数据中没有指向 KG 程序集的 TypeRef，.deps.json、obj/project.assets.json 和构建输出目录亦不含 KG 程序集，执行 --version 成功。GameplayChecks 121 项通过，EffectChecks 覆盖 274 张 Mod 谱、29 个对象。KG 构建成功并通过 185 项 --mpf-test。以上均为桌面验证。

用 --timeline 对照 1atest、ftsls、MPFProxyDemo、MPFSmokeTest、MPFFullTest 和 linedelta。每谱 321 个时点、合计 118770 个基础轨道值、六个 End 以及 Callback 列表完全相同。1atest 的同一 playspeed 错误原先由 KG Timeline 与 NVS 再次建立的音乐映射重复报告；最终路径只建立一次音乐映射，同一个错误仅记录一次。其余五曲的诊断序列完整相同。补丁顺序须将 nvs-custom-timeline 放在 nvs-custom-chart 及基础轨道补丁之后。

## NVS 自制谱启动与基础求值对照

tools/mpf-parity 支持 --benchmark。两端均以 Debug 构建，源版本加载工作区现有的 KG Debug 程序集；Rust 基础轨道库未加载时走纯 C#。macOS ARM64，.NET 10.0.14，关闭分层编译。同进程先预热一轮再测七轮，三张谱分别构造 RhythmSession，CustomGimmickPlayback 构造计时含暖文件缓存读取、基础轨道及 MPF 程序准备。求值阶段按 60 Hz 走 1200 帧，每帧读取全部已有通道；计时外排序键以固定两边的求和顺序。下表列七次测量的中位数。

| 谱面（通道） | 原构造 / ms | 迁移构造 / ms | 原采样 / ms | 迁移采样 / ms | 原采样线程分配 / B | 迁移采样线程分配 / B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1atest（7） | 15.126 | 0.278 | 2.224 | 0.853 | 796800 | 0 |
| ftsls（23） | 6.271 | 0.341 | 7.394 | 3.366 | 3984000 | 0 |
| MPFProxyDemo（180） | 14.302 | 3.098 | 69.436 | 27.677 | 8908800 | 0 |

这些图表的构造分配中位数分别由 1441312、807056、4174968 B 变为 191496、323184、3122792 B。采样只读取基础轨道。端点继承、即时开关和 freeze 的毫秒锁存由两端适配器共享。加载期缓存每个已登记通道的初值，避免首次写入前反复拆分图片/文字属性名；配置开关也在每次编译内按键读取一次。KG 的 Render fork、原版对象规则与 NVS 的即时判定、绘制命令和 GPU 工作量未计入此协议。

## 粒子预算与异常数据

BurstSchedule 为侧边爆发保留 GML repeat 的取偶舍入，为 plaudite 保留按正数向上取整的组数、成对粒子及重叠倒计时的注册顺序。KG 的离线发射器消费展开后的组数与种子。NVS 的谱面诊断用相同的事件展开和预算检查，在自制谱面预检时无需生成未使用的离线粒子几何。每事件 4096 组、每种发射器 100000 颗粒子的原限制继续生效。

两端的 register_mod、get_mod_val、set_mod_val、set_mod_val_at、tween_mod_val、tween_mod_val_at、call_callback_mod 和 call_callback_mod_at 现共用 MpfModCommands。该类型负责参数、代理号、注册阶段、起始拍 BPM 和调度顺序。宿主只提供值读取、写入、可选的离线结束时间扩展与事件接收器。未安装回调接收器的离线宿主继续收到明确错误。MpfModCommandChecks 从参数入口验证回调与跨 tick 写入。
