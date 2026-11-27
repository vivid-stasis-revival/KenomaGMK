# 图形调用审计

|模块|KG 调用|NVS 调用|行为与处理|
|---|---|---|---|
|Proxy 源区域|Graphics/Scene/ProxyGeometry.Sample|RhythmRendering/NativeEffectTimeline.Proxy|均以 320×180 逻辑画布计算有方向的源端点。默认横边 113 与 208 随 shxa 扩张。prcl、prcr 被修改后作为像素端点。prct、prcb 使用比例，顶边减一、底边向上取整。模式 00 忽略自定义端点。共享 ProxyCrop.Sample。|
|Proxy 投影|ProxyGeometry.Sample、ClipSegment、ClipRegion|NativeEffectTimeline.Proxy|KG 支持 prtrX/Y、齐次 W 裁剪、双轴斜切、自定义与原生不同角度。NVS 非 00 模式使用 originalLeft+47、rotdir 和水平斜切。需逐模式对照原版帧再合并。|
|遮罩|ProxyMask.AlphaAt|Assets/Shaders/proxy.frag、gameplay.metal|四边归一化距离除以至少 0.0001 的淡化宽度，相乘。NVS 波动采样前计算遮罩，并可执行反预乘处理。|
|应用 Surface|SceneRenderer.NativeComposition、NativeFeedback|GpuRenderer.Surfaces.DrawApplicationSurface|NVS 为窗口 Shader 使用独立 windowShaderTarget，以防正在输出的 fxA/fxB 同时成为输入。保持该资源隔离；尚缺图像回归。|
|设备|Graphics/SdlGpu/GpuDevice|Graphics/GpuRenderer|KG 拥有设备，支持无窗口导出、双帧呈现队列与三组 mesh 缓冲。NVS 构造函数创建 Metal 或 Vulkan 设备，释放阶段销毁。两者的生命周期不能直接用作借入设备的引擎 API。|
|Shader|MobileShaderPack、SwitchShaderPack、ShaderCompiler|GpuRenderer.CreateShader|KG 的 KMSH v1 内含完整源、格式、入口、uniform 偏移、sampler 名、二进制；Android 为 SPIR-V，iOS 为 MSL。NVS 自带 SPIR-V 与 Metal 源。不可仅凭扩展名交换，Switch 专用包需另行验证。|

KG 提交 983dacd 为代理裁剪复位同时识别十进制和导出的 float32 值。NVS 当前工作树同样作精确双值比较。任何 epsilon 比较都会吞掉邻近的自定义端点。NVS 图形目录历史仅有初始提交 8a561ca，应以工作树为准。

本次已核对上表中的调用和源文件。本表不代表全部特效、着色器绑定或后端帧一致性已经验证。

## 已提取的调用及验证条件

- 两份 `*-proxy-crop.patch` 在各自工程中引用 Graphics 并替换实际运行时取值路径。KG 还可以在它之后应用 `kg-projection.patch`，把投影、逆变换、线段与多边形的齐次裁剪交给 ProxyProjection。矩阵构造仍留在原宿主中，以保留 Custom、原生及 00 模式的取值差异。
- KG 外置资源模式 Debug 构建和 `--proxy-pick-test` 已在独立副本通过。43 项检查覆盖层次、输入优先级、反向裁剪、透视、遮罩及时间位置。运行使用 .NET 10 向前滚动和原有 C# fallback。NVS 的裁剪补丁通过独立副本的 Compile 目标，保留 2 项原 SDL3-CS nullable 警告。测试 NVS 时仍提供原 KG DLL 以满足余下引擎调用。
- 通过 `python3 tools/build_proxy_shaders.py` 离线编译当前 Vulkan Proxy 顶点和片段程序。源代码、工具版本和参数共同决定缓存键，另存二进制 SHA-256。运行 `--check` 验证文件、SPIR-V 指令边界、入口阶段与描述符集。MSBuild 的 `KenomaCompileShaders=true` 可以在构建阶段重建。默认使用随源码提供的 SPIR-V，不需在宿主安装 glslc。
- SDL3 库以 `ProxyShaders(device)` 借入设备并创建这两个 shader，自身 Dispose 释放所创建的句柄。片段 uniform 由四个 vec4 依次组成（waveX、waveY、maskStart、maskFade），片段采样器为槽 0。PreparePipeline 按附件格式、字节步长及 RGB 混合因子复用单采样管线。Bind 与 DrawBound 可在连续多批次之间复用状态；Draw 在单批次情形直接完成两步。宿主拥有 render pass、顶点缓冲、纹理、采样器、命令缓冲、swapchain，负责提交与同步。设备变更时先释放旧 ProxyShaders，再以新设备预热。
- 在 Apple M4 Pro 上运行 Graphics 测试程序的 `--gpu metal`、`--gpu vulkan`，由测试宿主创建无窗口 SDL_GPUDevice，分别验证 MSL 与 SPIR-V。两种后端均在同一借用设备完成两轮加载、预热、管线缓存复用、绘制及释放。每轮读回两张 4×4 RGBA8 图像。第一个用例验证左半遮罩保留蓝色、右半半透明红叠蓝；第二个验证反目标色 RGB 混合和独立 alpha，不透明背景应保持 alpha 255。容许红蓝最多 1 个量化台阶，绿色及 alpha 精确相等。Windows DXIL 已使用 Microsoft DXC 编译；Windows D3D12、iOS 设备及 Switch 尚未验证。该夹具使用合成图案，完整谱面仍缺跨宿主 golden frame。
- `python3 tools/build_proxy_platform.py macos --cross <SPIRV-Cross动态库>` 从上述 SPIR-V 生成对应平台的 MSL；目标也可为 ios 或 windows。Windows 目标生成 shader model 6.0 HLSL。脚本检查 vertex 属性、片段纹理、采样器与 uniform 槽。追加 `--binary` 调用对应 SDK（macOS / iOS 选用 macosx / iphoneos，Windows 调用 dxc）。`--check` 可脱离交叉编译器验证输入与各输出哈希；已有二进制时加 `--binary` 同时验证其哈希。
- 将 SPIRV_CROSS_LIBRARY 指向 SPIRV-Cross C 动态库，设置 MSBuild 属性 KenomaShaderPlatform=windows、macos 或 ios 可在构建时更新相应二进制。默认构建内嵌现有 SPIR-V、DXIL 与两份 MSL。设备支持 MetalLib 且存在同平台 SDK 产物时优先选用该产物。当前 Xcode 报告 Metal Toolchain 组件缺失，MetalLib 路径未实编，macOS 已以 MSL 驱动编译路径验证。
- NVS 的 GpuRenderer.CreatePipeline 与 KG Shader.Pipeline 用 ONE/ONE_MINUS_SRC_ALPHA 作为固定的 alpha 混合因子，即使 RGB 使用反色或乘法。NVS 代码注释将此前的错误同 Fibonacci glow 采样透明度关联。PixelFixture 已在 Metal、Vulkan 运行该 alpha 回归。

## NVS 实际渲染入口

`nvs-proxy-gpu.patch` 在 InitializeGameplay 中借用原 SDL_GPUDevice，提前创建公共 Proxy 管线。它保留 NVS 的 48 字节顶点步长（位置、UV、颜色之后的 clip 字段不参与 Proxy 着色）、RGBA8 目标、原采样器、每个 Proxy 的首顶点索引及 6 顶点三角形列表。宿主维持原来的 Proxy 历史缓冲与 Begin/EndPass，只在每一批连续绘制之前调用 Bind。波形周期为零时，DrawBound 使用原 NVS 的 0.0001，field-only 模式保留反预乘标记。

Surface 继续使用宿主专用顶点程序，fragment 借用同一个公共着色器。Metal 源中明确为 Surface 输出指定 locn0/locn1，其顺序与 Vulkan location、公共 fragment 和原有的 uv/tint 一致。桌面宿主将同一个 SDL 原生库解析器注册到两个托管程序集，保证共享句柄来自同一原生 SDL 库。移动平台打包仍待实测。NVS 的 Rust 渲染器仍引用 `gameplay.metal` 及旧 SPIR-V 文件，当前不能从宿主 Git 删除整包。

验证在 Apple M4 Pro、SDL 3.4.18、.NET Debug 下完成。分别构建独立的 NVS GPU 基线、接入公共 GPU 的版本和叠加其他引擎迁移补丁的版本，以相同资源运行 `--hidden --mute --verify-gpu`。三个版本各通过原有 52 项检查。两种迁移结果分别与基线对照，每份输出的 34 个 PNG 文件都逐字节一致。涉及实际 Proxy 位移、波形遮罩、透明场地、固定 HUD、窗口 Surface、反目标色混合、反馈及原生 shader 管线。这条验证不涵盖移动端、Switch 或所有谱面时间点。

可在宿主初始化阶段创建 `ProxyShaders`，用 `PreparePipeline(new ProxyPipelineDescription((uint)colorFormat, stride))` 在热路径外预热。宿主已开启 render pass 后，用同样的描述调用 `Bind(pass, description, vertexBuffer, sourceTexture, sampler)`，然后按排序后的 Proxy 逐次调用 `ProxyShaders.DrawBound(command, pass, uniforms, first, count)`。同一 pass 内切换其它状态后需重新绑定。宿主按其原有策略结束通道并提交。引擎不在此调用链中申请上传缓冲、读回纹理、等待 fence 或自行提交。

同一 PNG 编码器下可用 `python3 tools/compare_frame_sets.py <基线输出目录> <接入输出目录>` 严格比较文件集合及 SHA-256。34 帧基线摘要见 [NVS_GPU_FRAME_SHA256.json](NVS_GPU_FRAME_SHA256.json)。另用 60 Hz 诊断回放、静音自动游玩、相同本地资源和隐藏窗口采集了三张实际谱面。每张谱面的单个时间点在 NVS GPU 基线和组合补丁之间逐字节一致。

|谱面|请求时刻（秒）|接入后实际 Proxy|PNG SHA-256|
|---|---:|---|---|
|00 SHATTER|46.446296296|18 个，重放 GPU 历史|a0bbfaa75971d2060e98cb49197e6f3bbf9502264d34552ff567e1a115cb89cf|
|STARCRASHERS ENCORE|82.036362596|当前帧无应用|9561e6282f2a9957cb92492c394503fc1903443458d10d92ae41885be71a685c|
|Unraveling ENCORE|112.360759047|声明 1 个，当前帧无应用|cc639c4bcde7aa2e2d8b1caef11b90ccc5962153417e7c1a7687152fe5248445|

两份宿主的诊断元数据均缺 00 FINALE，故该难度未产生游戏帧。00 SHATTER 使用宿主已有的原始元数据。以上截图留在测试输出目录，仓库只包含摘要。

## 两宿主管线与性能

`kg-gpu-pipelines.patch` 将 KG 的 Shader.Pipeline、Shader.Dispose 接入和 NVS 相同的 SpritePipelineCache。KG 的两个 shader 句柄仍由原 Shader 持有，构造失败时释放部分资源，释放缓存前依旧调用原有 gpu.Submit 排空 CPU 绘制队列。缓存的实例布局使用四个 float4、步长 64；普通布局使用三个属性、步长 32；KG 保留原来关闭深度裁剪的设置，NVS 使用步长 48 并打开深度裁剪。iOS 静态链接 SDL 的移动工程引用声明 KenomaStaticSdl，以便从进程镜像解析符号；该平台未运行。

本机用同一份 ProxyGuidesTest 样例工程在 12 秒运行 KG 的 `--snapshot --scene`，启用 C# 后备求值，输出 1280×720。原 KG、接入裁剪/投影/管线缓存的独立副本与组合补丁副本各生成一张 PPM，全文件 SHA-256 均为 `5884359c8c776706b51734b97254fee760e0abcf151cd3bc5f7a148cf1711438`。宿主报告 obj_custom_gimmick、4 个声明的 Proxy。样例缺曲绘及背景粒子 glow 设置，宿主对相应效果给出非错误诊断，此帧不覆盖二者。这里未将两款宿主不同的 HUD、游玩逻辑或素材包人为归一化。

使用同机 NVS Debug 基线及组合副本，每次启动新进程运行 52 个 GPU 检查，使用各自相同的资源副本和复用的临时输出，每种版本预热一次，随后每轮交替执行顺序。脚本见 [gpu_fixture.py](../benchmarks/gpu_fixture.py)。

|版本|4 次实测秒数|中位数（秒）|
|---|---|---:|
|NVS 原 GPU 基线|1.746、1.697、1.722、1.655|1.709|
|NVS 组合迁移|1.782、1.744、1.877、1.688|1.763|

计时包含进程启动、加载资源、驱动管线创建、图像回读、PNG 编码和写盘；结果不能单独归因到每帧 CPU 或 GPU。未收集 GPU 时间戳或原宿主的每帧分配追踪。

最终复测在两个组合副本都接入公共 NoteMovement 和 Glow 后重新构建。KG 完整 Debug build 为 0 错误、0 警告；NVS 完整 Debug build 为 0 错误、2 项原 SDL3-CS nullable 警告。重新运行 NVS 的 52 项 GPU 检查和上述三张实谱回放，34 张夹具 PNG、3 张实际谱面 PNG 仍与既有 NVS 基线逐字节一致。KG 的 12 秒 PPM 再次与原 KG 基线完全相同。此组合验证仍保留 NVS 对其它 KG 类型的依赖。

## Surface 与纹理所有权

KG 的 Graphics/SdlGpu/Texture 既创建纹理及每纹理 sampler，又控制从预乘空间降采样生成的 mip 链。Target 的 Resize 已先创建新 Texture，但旧 Texture.Dispose 会调用 gpu.Forget，其中 Submit 可以失败。如果在这里抛出，新建且尚未发布的纹理原先没有清理路径。NVS 的 GpuRenderer.Composite.EnsureDrawableEffects 先释放旧句柄，再分别写入三个新句柄，部分创建失败时可能留下已释放的旧句柄。ApplyDrawableGlow 在第一个 glow 句柄非零后就跳过创建，分配至一半失败可能导致重试时以空附件绘制。这些失败路径由调用顺序确认；测试采用受控故障，未耗尽实际设备内存。

公共 Texture2D 借用 SDL_GPUDevice，独占单采样二维纹理及可选 sampler。提供 sampler 选项时保留 KG 的 min/mag、repeat、mip 过滤和最大 LOD；未提供时可绑定 NVS 原有的共享 sampler。SDL 释放函数由所有者调用一次，不强制等待设备空闲。KG 保留像素解码、mip 构造、上传策略和未提交队列的 Forget 操作。宿主在设备失效前释放附属资源，GPU 正在使用的资源由 SDL 延迟回收。

SurfaceGroup 在渲染线程维护同尺寸的独占资源组。Ensure 的稳定尺寸命中不分配；增加所需数量时只创建新槽；尺寸变化时先构建新组。旧组持有的所有资源在新槽构造完成且宿主确认清空引用后才释放。创建或队列清理失败时释放本次已创建的候选对象，旧资源身份、尺寸和槽数保持一致。group 的 release 回调仅回收资源，必须不抛出；宿主的可失败清理属于 beforeRelease。

应用 `kg-surfaces.patch` 前需先引用 KenomaGMK.SDL3。补丁接入 KG 的 Texture 和 Target。NVS 的 `nvs-surfaces.patch` 接入 drawable 分辨率的 composite 输入与双缓存，首次需要 glow 时再补四个附件；它独立保留 nativeCompositeApplication 的现有所有权。其它 NVS 纹理仍按各自的原始所有者释放。

Graphics 下的 SurfaceChecks 对同尺寸复用、原有 3 槽扩至 7 槽、扩容部分失败、整体 resize 部分失败、宿主清理失败、重试及重复 Dispose 进行回归。所有失败路径均验证旧句柄身份及活跃分配数量。真实 Metal、Vulkan 设备上的 PixelFixture 从 8×8 调整到 4×4，再扩充同尺寸的第二个附件，在保留原采样纹理和 sampler 句柄的同时完成离屏像素校验。

接入 Surface 补丁后再次构建两份完整桌面 Debug 宿主并生成全新读回。KG 0 警告、NVS 2 项原绑定警告，均无错误。NVS 52 项 GPU 检查通过，34 张夹具及三张实际谱面、KG 的 ProxyGuidesTest 场景 PPM 都与上文对应的原宿主基线逐字节相同。

## KMSH / KGSP 实际调用与包验证

KG 的 ShaderCompiler.CompileCached 根据编译符号从 MobileShaderPack.Load 或 SwitchShaderPack.Load 读取离线产物。补丁 kg-shader-packs.patch 保留原宿主的资源目录选择、移动端备用根目录、编译缓存、编译器与设备选择，将 v1 编解码、文件键、uniform 元数据及 GameMaker 片段源码适配迁到公共库。KG 的正常 Bake 和 Load 调用同一套公共实现。NVS 的原生 shader catalog、KG Android/iOS KMSH 及 Switch KGSP 的差异见 [完整绑定与文件清单](shaders/README.md)。

|字段|KMSH v1|KGSP v1|
|---|---|---|
|文件名|32 个大写十六进制字符加 .kgms|相同双累加器键加 .kgsp；两种格式均将顶点/片段标记 V 或 F 和换行作为散列前缀|
|头部|小端 KMSH、Int32 版本、UInt32 SDL 格式、bool vertex、完整适配后源码|小端 KGSP、Int32 版本、bool vertex、完整适配后源码；格式固定为 SPIR-V|
|元数据|入口；最多 1024 个 uniform（名称、类型、字节偏移）；最多 1024 个有序 sampler；native source|同左，字符串沿用 BinaryWriter UTF-8 七位长度前缀|
|载荷|最多 16 MiB。Android 为至少 20 字节、长度为 4 的倍数、magic 正确的 SPIR-V；iOS 为与 native source 对应、末尾带 NUL 的 MSL|使用相同的 SPIR-V 边界与 magic 检查。两者均拒绝尾随字节。|

在包含现有 KG 桌面打包所选 78 个 .frag 文件的临时目录运行原 baker。原工作树没有现成 KMSH/KGSP。旧代码先在 obj_starcrashers_gimmick 的 source-copy.frag 遇到重复 fragColor 声明。该 shader 已声明合法桌面 GLSL 输出。另有两份 GameMaker 在同目录导出、以后缀 .frag 命名的 HLSL9 程序，有对应的 GLSL_ES_Fragment.frag。原扫描将 HLSL 的 register 语法也提交给 GLSL 编译器。公共适配器保留已有输出声明，仅在存在 GLSL ES 配对时跳过明确的 HLSL9_Fragment.frag。其余候选及自定义额外目录沿用实际原流程。Switch 与 mobile 共用发现逻辑，各自保留平台格式与变体选择。

将上述 3 个阻塞输入从临时基线输入集中移出后，原 KG 每平台生成 47 包。接入公共代码、保留全部输入的副本各生成 48 包。相同文件名的 141 包逐字节一致，另有每个平台各一份原先无法正常烘焙的输出。原 KG 的两个实际 Load 方法能读取新版全部 144 个包，接入公共库后的 Load 也读取原版全部 141 个包。此验证使用桌面调用实际宿主方法，未测试 Switch、iOS 或 Android 真机。运行下列命令可验证实际包的文件键及逐字节回写。默认单元验证独立构造的 v1 文件、错误阶段/源码/版本、截断、错误长度、MSL 与 SPIR-V 损坏。商业资源正文及实谱包仅存在于私有临时目录。

    dotnet run --project tests/Graphics -- --shader-packs <directory>

## 音符及长押绘制、场景图层

KG NoteSkin.Note/Hold、星场皮肤的 DrawMaskedStarFieldNativeNote/Hold 及 NVS UiApp.DrawRhythmField 现调用 Graphics.Notes 的 SpriteAnchor 和 HoldGeometry。当前工程以 kg-note-geometry 与 nvs-note-geometry 补丁接入，两个 complete 补丁也包含这些调用。普通音符的旋转原点补偿保留原 Draw 运算顺序。上侧长押端帽为 hold_end，下侧为 hold_start。按住后两端钳制到逻辑 y=140，只画上侧端帽。本体从上侧加 4 开始，未按住时上下跨度减 7；KG 在 [-8,188] 逻辑 Y 边界前裁本体并同比裁 UV，NVS 保留原整张精灵拉伸和原有通道裁剪。

**原版依据及纠正。** NVS 本地 reference 的 gml_Object_obj_note_rendering_Draw_0.gml 第 11–12 行按 (rotation%360+450)%360 算横向补偿，第 90–92 行依次绘制 body、下侧 start、上侧 end。gml_Object_obj_pressed_holds_Draw_0.gml 第 41–44 行只保留上侧 end 帽。KG NotesExact/manifest.json 明确将 stopmotion/hold_head_L.png 映射至 sp_note_hold_start_stopmotion，旧 KG 却在上侧画 hold_head；默认皮肤的首尾都是 chip，很难直接发现。新实现修正了分帽皮肤和重合时的绘制次序。旧 KG 旋转时对角度先归一化再加 90，与原式在浮点边界并不等价；现在使用原 GML/NVS 的 double 计算，仍让宿主决定实际旋转精灵的角度。

**绘制入口验证。** 两个组合副本完整构建（KG 无警告；NVS 两项原 SDL3 绑定警告）。重新运行原 NVS 52 项 GPU 检查，34 张夹具 PNG、三张实谱 PNG 与前述基线逐字节相同；KG ProxyGuidesTest 12 秒快照与其原始 PPM 一致。另用 stopmotion 皮肤在第 2 条 chip 轨放置 1000–1250 ms 长按。旧 KG 与接入版在 0.9 秒只改变上下两端帽左右两侧的 8 个角像素，1.1 秒只改变保留尾帽的 4 个角像素。对照该皮肤资源的实际 alpha，在左上原点的 320×180 画布上，未按住时上帽下角与下帽上角为实心；按住时只剩上帽下角为实心。随仓库提供的 [实机像素回归](../tools/check_kg_hold_caps.py) 会临时生成该谱面并核对这些像素；图像资源由 KG 自己加载。

**图层合成边界。** KG SceneRenderer.DrawImages、NVS UiApp.DrawCustomImages 共享 LayerRange 与 ImageQuad，图片使用半开优先级范围 [min,max)，矩阵变换前的四角为 ±0.5。KG 的 Polygon 和 NVS 的 Canvas.ImageQuad 在适配器端保留各自的三角形顺序。KG 的房间深度区间为 (min,max]，以优先级=-depth 转换到公共区间；NVS 原接口为 [below,above)，直接以深度筛选。两种调用的边界值仍分别归入原来的渲染通道。宿主区间切点有真实差异，例如 KG 在音符之前渲染 [50,350) 图片，NVS 在音符之后渲染该段，这条顺序没有擅自改变。完整的场景 pass 顺序、音符可见窗口、实时判定与包内皮肤选择仍需独立验证。
