# 谱面与缓动审计

|模块|KG 调用与行为|NVS 调用与行为|合并边界|
|---|---|---|---|
|VSB|Core/Parsing/VsbReader.ReadMods 在读取对象名时按歌曲目录加载扩展表。音符为秒，Hold 的 extra[1] 仍是绝对毫秒；排序稳定。|Gameplay/VsbChartReader 保存 float 位模式、记录偏移、重复 extra 和 FF 之后的尾部。VsbChart.ActiveModBlock 取最后一块，Mods 汇集所有块。|保留原始毫秒和声明顺序，校验与运行投影单列；把整表当作 active block 会播放错误事件。|
|VSC|VscReader 对非法行累计诊断；第五列保留 CSM 3.4 的 modExtra，时间以 double 解析。|TextChartReader 读取 float 毫秒并稳定排序，忽略第五列。|公共格式必须容纳文本 double、源索引和扩展。不能先投影为 float 再导出。|
|VSM|VsmBeatRange.Parse 接受 start(:end:step)，Count 加 1e-7 防止小数末拍丢失。|TextMods 仅拆冒号，限制跨度，遇 custom 对象将内容留给 KG；回调由 mpf 段生成。|保留非字节资源名和括号形式，按输入预算限制展开。|
|VSP|Core/Editing/VspDocument.FromSession 决定图片根目录，Restore 持有暂存文件，写出保留换行风格。|Custom 对象沿用 KG 资源路径。|图片根目录交给宿主，文档暂存、撤销留在 KG。运行加载和姿态调用见下文。|
|时间|BpmMap.Time 接受拍并返回秒，原生点从零拍开始，固定 BPM 优先；谱内负时间速度覆盖首段。|NoteMotionTimeline.TimeAtBeat 用毫秒，额外加 Timing、Visual、Gimmick 三个 offset。|宿主做单位和偏移适配，保持 Tween 按起拍 BPM 计算整个持续时间。|
|缓动|Easings.Eval 按名字求 31 种曲线，先夹取并精确返回端点，内部未知名抛错。|NoteMotionTimeline.Ease 按 1–19 的文件编号求值，未知编号返回原进度，不夹取。|共用数学核，入口显式表达两种格式的定义域和未知值处理。|

NVS 的 VSB 读取器在历史 8a561ca 中已存在。KG 的 771c53e 涉及 MPF 预览和音乐控制别名；不能把该提交下的所有文件视为同一个 bug 的修复。两端都在工作树中对照，未将文本差异视为验证过的原版行为。

## 已提取的读取边界

VsbReader.Load 对 Stream 逐标记解析，依据有序扩展表生成带名称的轨道。VsbReader.ReadRaw 经同一个解码循环输出完整字节快照、SHA-256、FF 后尾部、源序音符、每个记录的偏移和类型、包含重复键的字段、所有对象块及最后活动块。Raw 允许存档检查非有限浮点位与超出 KG 业务范围的数据；构造严格 Chart 时才实施 KG 的 lane、浮点、proxy 和大小校验。二进制解码循环不会执行回调。

VspImages.Read 按 CustomImages.Load 的层声明顺序、图层优先级、条目优先级和源顺序排序。宿主负责定位 VSP、保证文本读取限额、读取图片头并提供尺寸；帧数、带宽整除、lane 和每图解码尺寸限制由公共读取器检查。姿态在 Graphics 求值，VSV 诊断留给宿主。

RhythmSession 初始化采用 baseBpm 的两倍，允许 0；无变速点时 BeatAtTimeMs 直接返回 songTimeMs/2000。BpmMap 表示正 BPM 的可逆映射，不能直接替换这个游玩入口。解析模块保留托管路径；目前这些托管入口不自动调用 KG Rust 快速路径。

## 本机语料差分

* ReVS/Assets/Original/Charts 的 805 个 VSB 以 ReVS 工作树的 VsbChartReader 和 VsbReader.ReadRaw 对读。873225 条音符、254323 条 mod、45 条回调、275 个 mod 块的偏移、索引、值、块属性，以及文件 SHA-256、负载长度和尾部数据一致。应用 nvs-vsb.patch 后，将相同 805 个输入的完整宿主公开模型（包括原始字节、派生属性、扁平事件和活动块）分别序列化与旧宿主比较，全部一致。
* 使用本机 KG Debug/net8.0 的既有程序集作为另一对照。原生库在临时工具输出目录不可用，因此走 KG 的 C# 回退路径。相同 805 个 VSB 有 783 个成功，严格 Chart 的 notes/mods/perFrame/objectName/proxies/proxyCountDeclared 与 KG 相同；21 个被双方以 Hold 结束过早拒绝，另一个被双方以非有限浮点数拒绝。
* KG Samples 全部 14 个 VSC/VSM，与 KG 托管对照的 Notes、Mods、PerFrame、Diagnostics、ObjectName、Proxies、Metadata 的序列化结果一致。该比较没有验证环境中 KG DLL 与其工作树的构建时间一致性。原版资源仅在本地读取。

## VSB 解析基准

在 macOS 的 .NET 8 Release 进程中将同一批 805 个文件预先读入内存，按文件名排序。每批解析 873225 个音符，包含输入快照和 SHA-256 的成本。关闭分层 JIT，三组预热后轮换三个实现的运行顺序；下表取九组的中位数。每批开始前强制回收，分配量使用当前线程的分配计数器，未测量峰值内存。

|每批解析器|毫秒|托管分配 MiB|
|---|---:|---:|
|NVS 原始 VsbChartReader.Read|48.9|153.01|
|KenomaGMK VsbReader.ReadRaw|51.2|113.27|
|接入 ReadRecords 的 NVS 宿主入口|51.9|115.42|

在这次样本中，接入后的 NVS 用时增加 3.0 ms，分配减少 37.59 MiB。机器负载、JIT 设置和语料规模影响耗时。首轮实现先生成引擎记录再复制到 NVS 模型，每批约 232.57 MiB；最终接口逐条交付给宿主构造器，直接复用宿主数据结构。

复测命令为 `python3 benchmarks/VsbCorpus/run.py <原NVS工作树> <应用补丁的NVS副本> <VSB语料目录> --dotnet <dotnet路径>`。原始和适配源码只在临时差分程序中引用，引擎构建没有这两个依赖。

## 自定义图片与字幕的宿主调用路径

KG 的 CustomImages.Load 在歌曲目录发现与工程覆盖之后，将 VSP 行和只返回图像头尺寸的函数交给 VspImages.Read；宿主保留纹理、文件大小策略和 VSV 兼容性诊断。NVS 的 CustomGimmickPlayback 构造函数通过同一个 KG 加载入口使用该解析器。CustomImages.At 将轨道与 NoteMotion 取样送入公共 Graphics 姿态求值器。CustomText.Load 保留配置、文件发现、编辑文本覆盖与源文本，TextCues.Parse 使用宿主的 cue 工厂直接生成记录。解析器保留同拍顺序、只拆第一个逗号、{n}/{comma}/{t} 转义和无效行诊断。NVS 的 track.At 与 KG 的 Track.At 通过相同二分上界选取同拍最后一条。

KG SceneFont.Draw 和 NVS CustomGimmickPlayback.DrawText 使用 CustomTextLayout 的负角度旋转、缩放、平移、行距和垂直对齐。KG 仍对齐值四舍五入再模 3；NVS 截断并夹在 0..2。KG 的 Wrap 删除 CR、展开制表符且裁掉行尾空白，NVS 按空格测宽，两者继续使用各自的字体测量、断行和坐标取值顺序。幽灵预览与命中框也留在 KG。

比较原与已接入的 KG 公开 CustomImages.Load 和 CustomText.Load，在 Samples 中带 VSM 的七个项目逐项序列化图片声明、资源集合、字幕轨道、已声明 ID 和诊断，结果一致；这只覆盖加载阶段，未运行 GPU 字体或图片绘制。


## BPM 与时钟接入

kg-timing.patch 保留 KG.BpmMap、Segment 和其公开列表，原生 TryBuildBpm 继续优先用于没有对象变速覆盖的情况。托管回退只枚举 type 3 的时间记录并交给 Core 的 FromChanges；固定 BPM 跳过变速记录，对象表要求从零拍开始、同拍末项覆盖。每次查询读取宿主当前段列表。

nvs-timing.patch 保留 RhythmSession 从源序记录构建游玩段的顺序与初速规则；BeatAtTimeMs 连减三个校准项，随后使用公共二分查找和毫秒换拍函数。NativeEffectTimeline 的对象覆盖和 NoteMotionTimeline 沿用源序查找，选择首个未来段前一条。空谱使用 2000 毫秒一拍且忽略偏移。游玩 BPM 为零时允许拍数冻结，求逆时保留除零产生的 IEEE 无穷或 NaN。现有玩法检查新增针对相同起拍的冻结和恢复锚点、三个偏移、空谱与零速逆换算的宿主测试；加全谱库存的结果为 120 项通过。

## 资源发现与大小限制

SongResources.FromFile 根据已选文件确定难度、匹配同名谱面和同难度/全局 VSM，读取 VSP 与字幕时分别遵循原来的发现策略。填入 WindowMotion、内存 ConfigOverride 后，普通配置整体覆盖磁盘配置；独立窗口配置仅覆盖包含的键，其余键回退到难度优先的曲包配置。未加全局缓存，每次 Config/ConfigString 仍可读取磁盘更新。图片在一次 VSP 解析中按绝对路径复用头信息；字幕可接受明确挂载和内存编辑来源。KG 的歌曲信息、音频、曲绘优先级和 UI 项目元数据仍留在 SongFiles.Open。NVS 音乐及封面由自身玩法管理；普通演出不再要求创建 KG 编辑器项目。

NVS 的 RhythmOptions.UnlimitedChartSize 可显式开启/关闭桌面自制演出的常规容量上限。未指定时只读取旧本机设置中的布尔项，缺文件或错误回退到有限制；移动端强制限制。KG 适配仍用其当前加载上下文，verify 和 required 模式没有改为静默降级。

VsbExtraMods 保留曲包 gimmick-object.json、共享 Gimmicks/<object>/manifest.json、内嵌定义的查找顺序。曲包和共享覆盖存在但扩展表无效时返回空表，保留 mod_N 编号用于诊断。路径逐段检查符号链接目标。KG 默认模式仍采用完整定义解析回调；NVS 的轻量协议读取校验对象名、额外表、旧 perFrameFunctions，不校验其余 KG 专用组件。NVS 编译对象表与 KG 完整的 29 个 manifest 中的 extraMods 顺序逐项一致。无有效外部覆盖时 Base/Custom 的回退表为空。

ImageObjects162、TextObjects 各在 0、125、500、1000、2311、4100、6200、8999 ms 使用原 NVS 与已接入 NVS 的 NativeEffectTimeline.Evaluate 进行对照。两端的 CustomImages、Text、Globals、Events、SongSeeks、Unimplemented 以及矩阵字段的序列化结果一致，共 16 帧、16 条图片命令和 9 条文本命令。原侧以真实 KG DLL 的托管回退为基线，新侧使用公共 CustomTimeline。可用 tools/custom-scene-parity/check.py 重跑，参数依次为原 NVS、已迁 NVS、KG Samples 和原 KG 程序集输出目录。

在旧与已接入的 KG 公开入口上，对 819 个输入使用相同初速 125.3 BPM、偏移 271 ms，对每个成功解析的谱面比较完整变速段表、每个锚点上双向查询，以及 -40、0、0.1、1、9、30、3000 的拍、秒和当前 BPM 查询。结果或拒绝原因逐项一致。

## 公共原生谱面解析入口

两个宿主的最终补丁均使用 KenomaGMK.Native.ChartReader。KG 的旧 RustEngineBridge 只保留参数/记录转换与宿主自测，原生包 ABI、UTF-16/32 VSM 转码、大文件私有快照、APFS 写时复制、重复 VSC 音符压缩、原生返回包释放和差分校验在公共库维护。KG 桥接紧凑记录时，同一实例的音符只映射一次。Core 各读取器继续支持纯托管、无 SDL 的解析。

* Managed（off）走托管入口。Auto 在库或入口不存在、原生预算/格式不适用时重新走托管解析。Required 对原生失败抛异常。Verify 将原生成功结果与托管解析逐记录比较，结果不一致直接抛出；遇到需要托管诊断的输入可报告原因并走托管路径，缺库不视为验证通过。
* 新 VSB 原生包保留结束标记位置。多对象块、后置对象头和需按托管规则转换的 Hold 扩展交回托管处理。该快路径生成严格的运行时 Chart，原始字节保真读取仍由 ReadRaw/ReadRecords 负责。
* macOS ARM64、Release、真实 libkenoma_native.dylib 的四种模式均通过合成 VSC/VSB/VSM、内存 VSM、BPM、FF 尾部和扩展 ID 测试；移除动态库后 Managed/Auto 通过同组用例。Verify 在 805 个 VSB 上与严格托管路径一致，783 个成功、22 个同因拒绝；另有 2 个已成功读取的谱面在正 BPM 映射构造阶段被双方拒绝。14 个样本 VSC/VSM 通过相同核对。
* 不含 KG 的 NVS 副本以 Required 模式通过 GameplayChecks 的 120 项检查，Verify 模式的 16 个自定义场景帧也与旧 NVS 一致。KG 自身 --rust-engine-test、--chart-size-test、--large-chart-test 均经公共桥通过。公共库不会随包提供原版游戏数据。

## NVS 文本 VSC 游玩入口

NVS TextChartReader.Load 通过公共 VscReader.ReadRecords 读取音符。严格文档读取与游玩读取共用注释判定、行序与列拆分。游玩读取直接解析 float32 毫秒并按文件顺序交付，宿主保留原始字节和 SHA-256，按源索引记录同刻音符并稳定排序。类型和轨道保持 byte 语义，缺少第三列仍跳过，格式错误与 byte 溢出仍分别抛 FormatException 和 OverflowException。游玩类型 3 的第四列继续采用第一组元数据最后一个冒号后的值。

两棵本机源码及其已有构建目录共有 77 个 VSC 路径，对 VSC 和对应 VSM 内容合并重复项后得到 7 对不同输入。其中 5 对的公开宿主模型与基线一致，1 对仍产生相同的未支持 VSM 错误。第 7 对 ReusableObject 原来因注释 `// time_ms,type,lane` 被当成时间解析而失败。单独读取原封不动的 VSC，现在返回 14 个音符并保留原始文件字节；带回同目录 VSM 则继续报 NVS 不支持 obj_reusable_demo 的 emit_pulse。该功能差异属于对象扩展支持范围。带 UTF-8 BOM、负零、两种注释、稳定同刻顺序、未校验的原始 lane 与 Hold、错误数值及类型溢出的新增 NVS 宿主回归通过；加全 VSB 库存，GameplayChecks 共 121 项通过。
