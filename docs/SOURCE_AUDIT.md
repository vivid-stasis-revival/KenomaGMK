# 源码审计（进行中）

审计输入为 KG 79b6bcf 和 NVS 0df45b7 的实际工作目录。NVS 有未提交的 SDL 绑定、Shader 和 Rust 游玩改动，提交号不能独立还原该输入。

NVS 的 src/NullifiedVS/NullifiedVS.csproj 使用 net10.0，并导入 integrations/KuroakiRuntime.props。该文件将 KG 的 MpfScriptLanguage.cs 编进宿主，从同一个 Debug/net8.0 目录解析 KG 和两个 Stb 程序集；其中 CheckKuroakiRuntime 在 DLL 缺失时主动中止构建。仅修改 ProjectReference 无法取代这些类型。

KG 的 KuroakiGimmick.csproj 在桌面使用 net8.0，Switch 和 ShaderBaker 使用 net9.0。Release 指定 RID 时默认 NativeAOT，可启用完整裁剪。SDL 原生包为 3.4.16。NVS 内置 SDL3.Core.cs，依赖声明记录开发机使用 SDL 3.4.18。合并时要核查实际结构布局与扩展入口。

KG RustNoteBridge 的顺序布局和 kg_core_motion_indexed 将可见索引与轨道数据一次传入，缺少 indexed 入口可走旧批处理；verify 模式逐项比较托管参考公式。rust/kg-native-core/src/lib.rs 包含独立运动核。audio、chart、source_ffi、timeline_runtime 是独立模块。NVS NoteMotionTimeline.Position 从实时 session、sourceFrame 和 lane 合成时间差及偏移，输出最终坐标；公共批处理只能代替输入已归一化的计算。

NVS 自带 EffectChecks、GameplayChecks、GpuChecks、NativeAudioChecks、RenderParityProbe、SongInfoChecks，KG 有 Regression、Performance 和 ProjectBackups。NVS 的旧 Crimson 对照图受 Transport.Seek 按音频时长截断影响，不适合作为 195.007 秒的 golden frame（docs/gameplay/V3-COMPARISON-CORRECTIONS.md）。

当前清单和专题审计仅覆盖已检查的路径。逐行为判等与两端完整调用链验证仍在进行。

source-inventory.tsv 对两棵 Git 工作树中的源码与配置按路径、字节数、SHA-256 记录。由 tools/source_inventory.py 使用 git ls-files -co --exclude-standard 生成，因此被源项目忽略的本地参考资料不在索引中；指纹覆盖与人工语义覆盖是两个指标。

详细路径与判定分别见 CORE_AUDIT.md、RUNTIME_AUDIT.md、GRAPHICS_AUDIT.md。Core 比对了 NVS 的 805 份 VSB、873225 个音符、254323 个 mod、45 个回调和 275 个对象块。KG 严格投影接受其中 783 份，另 22 份的新旧异常原因一致。KG 的 14 份文本 VSC/VSM 样本也已对照。

## 平台、资源及验证工具

- 两个 Android 应用都使用 net10.0-android / android-arm64。NVS Game.props 从宿主的 src 树编译，链接 SDL3.Core.cs，Android 项目带 sdl.jar、gameactivity.jar 和 jni 库。KG 通过 Kuroaki.Mobile.props 编译相同的 src，Android 项目另有 SDL Java 绑定工程。只改桌面 csproj 不足以接入移动端。
- 两个 iOS 应用都使用 net10.0-ios / ios-arm64。NVS 引用 SDL3.framework，KG NativeReference 使用 ForceLoad 的 libSDL3.a。公共 SDL 的 KenomaStaticSdl 编译属性对应静态入口。NVS 的解释器及代码签名配置和 KG 的 AOT/TrimMode 留在原 iOS 工程。
- KG Switch 的 build-native-aot.sh 运行 generate_sdl_shim.py，原项目另有 SwitchShaderPack 与平台加载器。新的普通 SPIR-V/DXIL/MSL 包只包含 Proxy；尚未把 Switch shader 资源与 ABI 验证迁到公共工程。
- KG 固定时刻导出可以保留编辑时的 320×180 场景逻辑，在不同尺寸的源纹理上 glow 应使用真实 texel。NVS 区分 nativeCompositeApplication 与 drawableCompositeInput，先上采样会改变 OLDTV 噪声相位，详见 GpuRenderer.Composite.DrawAfterGuiComposite。图形对照保留宿主使用的输入资源、视口与呈现顺序。
- 部分历史只存在于当前 NVS 的未提交工作树。KG 保留了如 771c53e（MPF 预览与音乐别名）、3ff4fa8（交互式 HOM 回拖）、79b6bcf（glow 纹理尺寸）、876bbe7（脚本运行错误后禁用）等可定位的提交；各项是否已迁入见 BUGFIX_INVENTORY.md。
