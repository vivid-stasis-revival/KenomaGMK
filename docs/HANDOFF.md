# KenomaGMK 交接记录

日期：2026-11-28。本记录面向继续开发的会话；以工作树实际状态为准。

## 仓库与版本

|仓库|分支|HEAD|说明|
|---|---|---|---|
|`/Users/bennett/KenomaGMK`|`master`|最新提交|最后代码提交为 `8e623b3`（net10.0 迁移）；其后的提交为本轮交接与验收文档。已推送到 `git@github.com:vivid-stasis-revival/KenomaGMK.git` 的 `master`|
|`/Users/bennett/KuroakiGimmick-v0.1.1`|`integration/kenomagmk-v0.2.0`|`4f72119`|已提交并推送：迁移、Shader 预热、net10.0、`v0.2.0 / 27.0`、CI/发布包修复、帧同步恢复；`09d4a94` 为主要修复提交|
|`/Users/bennett/ReVS`|`integration/kenomagmk`|`0df45b7`|工作树含上一轮迁移与 net10.0 子模块更新；源码尚未提交|

两个宿主的 `ThirdParty/KenomaGMK` 工作树与索引均已固定到代码提交 `8e623b3`：

```text
8e623b3 Target net10.0 across public libraries and tests
fd0bf27 Count pipeline cache hits without blocking submissions
d47c791 Track proxy shader preparation accurately
4f76fb0 Scope startup diagnostics to rendering devices
75945c1 Add shader and pipeline startup diagnostics
6114e7f Finalize cache locking, platform notices and startup validation
```

KG 的 `ea3917c` 已包含暂存的子模块指针与全部宿主源码；`843f4a2` 修复 CI 的子模块检出与 net10 路径，`2bd06a3` 移除 Switch NRO 构建并串行化 NativeAOT、隔离发布 Baker，`f0a7e4f` 修复移动 Baker 的 `obj` 隔离，`09d4a94` 清理发行包中的 ThirdParty 子模块并恢复双帧在途限制，`a0a0fbb` 使用跨平台 `python` 调用打包助手，`4f72119` 将第二处发行包数量断言也改为 5。NVS 的 gitlink 已暂存为 `8e623b3`，但 NVS 源码改动仍未提交。

KenomaGMK 已推送到 `origin/master`；KG 已推送到 `origin/integration/kenomagmk-v0.2.0`。NVS 未推送。

## 本轮完成

### 公共 `KenomaGMK.SDL3`

- `ShaderLibrary` 新增真实计数：登记/准备阶段、唯一阶段键、后端转换、GPU Shader、图形管线、管线缓存命中、按需创建，以及启动后内置准备/Shader/管线意外创建。
- `StartupCompleted` / `MarkStartupComplete` 保留；KG 使用设备级 `GpuDevice.ShaderStartupComplete`，避免并行导出设备把正常预热误计为异常。
- `SpritePipelineCache` 可接收 `ShaderLibrary`、`builtIn` 与 `startupComplete` 回调；命中计数使用原子递增，不阻塞提交。
- `ProxyShaders` 记录实际阶段准备与 GPU Shader 创建，并区分内置/非内置。
- `Clear()` 重置阶段登记、准备键与启动完成状态；GPU 对象仍由宿主释放。

### KG

应用版本已升级为 `v0.2.0 / 27.0`，构建序号 `2700`；csproj、运行时常量、Android/iOS 应用版本与 Info.plist 已同步，`--version` 与 v0.2.0 NativeAOT 包均验证。版本改动与 Shader 改动一样仍未提交。

目标框架已统一到 .NET 10：公共库与测试、KG 桌面/Shader Baker/Switch/测试/辅助工具均为 `net10.0`；NVS 桌面与测试为 `net10.0`；移动端为 `net10.0-android` / `net10.0-ios`。KG 的 `build-rustbridge.sh` 现在同时构建并 staging `libkg_native_core` 与 `libkenoma_native`，避免 JIT 输出缺少公共原生库。

启动构造期创建的内置 Shader：

```text
Canvas.Basic / Canvas.NoteInstances
SceneRenderer.proxyShader / projectiveProxyShader / fieldComposite / proxyGuideShader
CustomEffects 的 13 个固定 shader + nativeTwirl + nativeZoom
CustomGimmickRenderer.fireworkCutout / fireworkComposite
NativeGimmickRenderer.roomLayerComposite / starcrashNoteMix
CheckerboardRenderer.composite
NoteSkin.greenleftStraight
Viewer.timelineNotePainter
```

Basic 与实例化音符管线按 RGBA8 与交换链格式预热真实混合组合：

```text
SourceAlpha / InverseSourceAlpha
InverseDestinationColor / InverseSourceColor
InverseDestinationColor / Zero
DestinationColor / Zero
SourceAlpha / Zero
One / Zero（仅 Basic）
```

`NativeGimmickRenderer` 中由谱面/对象定义决定的 Shader 仍按会话创建，并以 `builtIn: false` 分类。`Viewer` 在 Canvas、SceneRenderer、TimelineNotePainter 完成后调用 `MarkShaderStartupComplete()`。`KENOMA_SHADER_DIAGNOSTICS=1` 在启动完成与退出时打印计数。

### NVS

启动时创建 ui/post/fx/multiply、43 个 native catalog 片元、菜单阶段，并在 `PrewarmPipelines=true` 时创建：

```text
surfacePipeline
inversePipeline
inverseZeroPipeline
maskMultiplyPipeline
premultipliedPipeline
spriteCopyPipeline
native 43 条管线
menuPipeline
```

完成后调用 `MarkStartupComplete()`。`KENOMA_SHADER_DIAGNOSTICS=1` 输出驱动、native Shader 数、启动与退出计数。

## 实际验证

### KenomaGMK

|命令|结果|
|---|---|
|`dotnet build KenomaGMK.sln -c Release`|成功，0 警告 0 错误|
|`tests/Core`|通过|
|`tests/Runtime`|13 组 PASS|
|`tests/Graphics`|ProxyCrop、投影、SurfaceGroup、VSP、ShaderPack、音符几何通过|
|`tests/Graphics -- --shader-cache <目录>`|冷/热、单阶段失效、损坏恢复、强制重建、清理、仅内存缓存通过（连续两轮）|
|`tests/Graphics -- --gpu metal`|2 轮、遮罩与反相像素通过|
|`tests/Graphics -- --gpu vulkan`|失败：`SDL_HINT_GPU_DRIVER vulkan unsupported`，本机无可用 Vulkan/MoltenVK|
|`cargo test --offline`|25 通过、2 忽略|
|`cargo test --release -- --ignored --test-threads=1`|2 项大输入压力通过|
|`tests/Native --require-native`（真实 dylib）|8192 次运动差分，`native=True`，4 种解析模式|

### KG

|命令 / 场景|结果|
|---|---|
|`scripts/build-rustbridge.sh`|构建成功；脚本自身在 `--rust-bridge-test` 前因运行目录缺 `libkenoma_native` 失败，手动补齐后四个自测通过|
|`--rust-bridge-test`|ABI 与 32,768 次 native/managed 差分通过|
|`--rust-engine-test`|native VSC/VSM/BPM 通过|
|`--rust-timeline-test`|31 条缓动、反向 seek、同刻事件、Proxy 隔离通过|
|`--rust-audio-test`|Rust PCM 解码通过|
|CPU Regression（完整默认）|`ALL REGRESSIONS PASSED`（本地测试工作树；`tests/` 被 `.gitignore` 排除）|
|`--ram-crop-gpu` / `--native-empty-proxy-gpu` / `--native-layer-alpha-gpu` / `--plaudite-background-gpu` / `--generic-components-gpu`|全部 PASS|
|`NativeCompositionGpu` / `NativeProxyGpu` / `NativeShaderModesGpu` / `NativeCriticalScenesGpu`|通过（29 对象 / 34 GPU 帧、13 关键场景）|
|`--smoke-proxy-guides`|exit 0，全部 PASS|
|EditorDemo 45 秒快照|48 KSP、51 GPU Shader、42 管线；退出时 `unexpected*=0`；两次运行与 AOT 成品截图 SHA-256 一致|
|动画曲绘 61950×150、413 帧|分块上传正常；修复前首次多建 1 条 Basic 管线，修复后 `unexpectedPipelines=0`|
|烟花飞行/爆裂|真实改变 63,021 字节；`unexpected*=0`|
|Starcrashers/Greenleft 0.5s、217s|`unexpected*=0`；动态对象 Shader 新建管线被计为非内置|
|Angelstar RoomFX / Plaudite|`unexpected*=0`；动态对象管线被计为非内置|

Shader 准备耗时（Apple M4 Pro，Metal，隔离缓存）：

|项目|冷|热|
|---|---:|---:|
|KG JIT，48 KSP|105.72 ms|29.42 ms|
|KG NativeAOT，48 KSP|未单独测|16.73 ms|
|NVS 桌面，48 阶段|56.60 ms|20.68 ms|

这些只覆盖 Shader 阶段准备与内置管线预热，不是完整应用启动。完整进程墙钟与限制见 `PERFORMANCE.md`。

### NVS

|命令|结果|
|---|---|
|`tests/GameplayChecks`|120 通过，0 失败|
|`tests/EffectChecks Assets/Original/Charts <out.json>`|274 张谱、29 对象、35 夹具|
|`tests/GpuChecks Assets <out>`|52 项通过；启动后 `unexpected*=0`|
|`--verify-gpu --assets Assets --output <dir>`|52 项通过；43 native Shader、52 GPU Shader、55 管线；退出时 `unexpected*=0`|
|`RenderParityProbe`（unraveling ENCORE 60s）|连续两次 7/7 文件逐字节一致；`unexpected*=0`|
|`PrewarmPipelines=false` 对照|启动 4 条管线、延迟创建至 53 条；34/34 PNG 与预热版本逐字节一致|

## 发布产物

|目标|路径|大小 / 状态|
|---|---|---|
|KG macOS ARM64 NativeAOT|`/Users/bennett/KuroakiGimmick-v0.1.1/dist/KuroakiGimmick-v0.2.0-osx-arm64-NativeAOT-20261128-202209`|net10.0；目录约 335 MiB；ZIP `290299670` 字节；包内 `--version` 为 `v0.2.0 / 27.0`；无 `examples/`、`Samples/`、`KenomaGMK` 源码|
|NVS macOS|`/Users/bennett/ReVS/dist/NullifiedVS.app`|`3556676993` 字节，7246 文件；net10.0；私有 .NET 10.0.1；ad-hoc 已校验、未 notarize|
|NVS Android ARM64|`/Users/bennett/ReVS/dist/mobile/NullifiedVS-arm64-unsigned.apk`|`2920063188` 字节；net10.0；zipalign 通过；未签名|
|NVS iOS ARM64|`/Users/bennett/ReVS/dist/mobile/NullifiedVS-adhoc.ipa`|`2927811807` 字节；net10.0；ad-hoc 签名，arm64，无 TeamIdentifier；`unzip -t` 通过；未实机安装|

KG AOT 与 NVS macOS 成品均已实际启动并执行 GPU 验证；Android/iOS 只完成构建与打包，没有设备运行。

## 已知问题与阻塞

1. **KG Regression 测试工作树**：备份断言已改为 `ProjectBackups.Folder`，完整 Regression 本地通过；但 `/tests/` 在 `.gitignore` 中，测试源码不随仓库提交。CI 的 RustBridge job 不运行该套件，只运行桥接与参数化检查。
2. **Vulkan**：本机 SDL 无法加载 Vulkan 驱动（无 MoltenVK），未取得 Vulkan 像素证据。
3. **Android 签名**：`.cache/mobile-signing/Nullified.jks` 存在且未被修改，但本轮环境没有 `NULLIFIED_KEYSTORE_PASS`。构建、资产打包与 zipalign 成功；`apksigner` 因密码错误失败。不要重新生成 keystore。
4. **iOS 工具链**：系统 .NET iOS workload 26.5 要求 Xcode 26.6，本机为 26.2；使用仓库内 `.cache/mobile/ios-sdk`（iOS workload 26.2.10197）构建成功。不要用系统 workload 直接重试。
5. **未实机验证**：Android/iOS 无可刷写设备；Windows D3D12、Linux、Intel macOS、Switch 本轮未运行。
6. **KG 本地 JIT 运行目录**：`bin/Release/net10.0` 根部需要 `libkg_native_core.dylib`、`libkenoma_native.dylib` 与 SDL3/shadercross 依赖。`scripts/build-rustbridge.sh` 现在会构建并复制两个 Rust 库；SDL3 依赖仍来自 RID 输出或本机安装。AOT 包内布局正确。
7. **磁盘**：本轮曾因 `/tmp` 上一轮 APK/IPA/尺寸临时产物占满磁盘；已删除这些可重建临时文件。移动端产物合计约 6 GB。
8. **发布包内容审计**：本轮实际检查了 KG macOS AOT 包的禁止目录与原生依赖、NVS macOS/iOS/Android 包的运行时与签名状态；没有重新逐项审计 Windows/Linux 包的 DXIL/MSL 重复、Android 包是否夹带桌面原生库、所有第三方许可证闭包。不能把本轮构建成功等同于这些静态包内容已全面验收。

## 未提交改动

### KenomaGMK

- 已提交本轮公共代码与统计接口。
- 工作树仍有上一轮的 `README.md` 修改、`docs/integration/**` 与 `docs/NVS_GPU_FRAME_SHA256.json` 删除，以及本轮 `docs/HANDOFF.md`、`SHADER_STARTUP.md`、`PERFORMANCE.md`、`PLATFORMS.md`、`DELIVERY.md`、`MIGRATION_PLAN.md` 修改。
- 未跟踪 `codex-session-01a21afe-…md`，不属于本轮。

### KG

`ea3917c` 已提交并推送以下 Shader 相关文件（`09d4a94` 加入 CI 修复、Switch 移除与并发隔离）：

```text
src/Graphics/SdlGpu/Canvas.cs
src/Graphics/SdlGpu/GpuDevice.cs
src/Graphics/SdlGpu/Shader.cs
src/Graphics/Effects/CustomEffects.cs
src/Graphics/Effects/CustomGimmickRenderer.cs
src/Graphics/Effects/CustomGimmickRenderer.Fireworks.cs
src/Graphics/Effects/NativeGimmickRenderer.cs
src/Graphics/Effects/NativeGimmickRenderer.PartialSkinBlend.cs
src/Graphics/Notes/NoteSkin.cs
src/Graphics/Notes/NoteSkin.Greenleft.cs
src/Graphics/Scene/SceneRenderer.cs
src/Graphics/Scene/SceneRenderer.ProxyGuides.cs
src/UI/Viewer.cs
src/UI/Viewer.ProxyGuidesSmokeTests.cs
```

该提交也包含上一轮 NoteGeometry/HoldGeometry、GlowPasses 等迁移。`packages.lock.json` 已按 `net10.0` 重新生成并通过 `--locked-mode`。

版本升级已在同一提交中包含以下文件：

```text
KuroakiGimmick.csproj
src/Core/Projects/Paths.cs
platform/mobile/Kuroaki.Mobile.props
platform/mobile/android/Kuroaki.Android.csproj
platform/mobile/ios/Kuroaki.iOS.csproj
platform/mobile/ios/Info.plist
README.md
CHANGELOG.md
docs/RUST_RUNTIME_V030.md
scripts/build-rustbridge.sh
scripts/build-rustbridge.ps1
```

### NVS

本轮 Shader 相关修改（均未提交）：

```text
src/NullifiedVS/Graphics/GpuRenderer.cs
src/NullifiedVS/Graphics/GpuRenderer.NativeShaders.cs
```

这两个文件也沿用上一轮未提交的 VSB/资源/原生 Shader 迁移。其余大量 `M`/`??` 文件是上一轮工作，不应混入。`ThirdParty/KenomaGMK` 已暂存到 `8e623b3`；`THIRD_PARTY_NOTICES.md` 与 `mobile/package_assets.py`（忽略临时目录清理错误）也有本轮小改动。

## 下一阶段优先任务

1. NVS 仍用部分暂存提交本轮 Shader 与 net10.0 子模块更新；KG 已完成（`4f72119`）。不要把上一轮无关文件一起提交。
2. 用用户持有的密码对现有 keystore 重新签名 Android APK；在真实设备上安装并验证 Vulkan 渲染与触摸输入。
3. 在真实 iPhone 上验证 ad-hoc IPA 的安装边界；正式签名需单独配置。
4. 继续原版对象控制器迁移：先建立 KG `NativeGimmickRenderer` 与 NVS `NativeEffectTimeline.Behaviors` 的逐对象命令清单，再做同状态差分。
5. 在可用 Windows/Linux/Vulkan 环境补齐 D3D12、Vulkan、Linux 实机渲染与 GPU 时间戳；当前不得把交叉构建当作实机通过。
