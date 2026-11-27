# KenomaGMK

**Cross-Platform Gimmick Runtime & Rendering Engine**

**One runtime. Multiple hosts. One source of truth.**

KenomaGMK 从 Kuroaki/Gimmick 的编辑器预览与 NullifiedVS 的实时游玩中提取共同实现。两个独立宿主副本已通过 ProjectReference 运行公共 CustomTimeline、MPF、资源读取及渲染组件。NVS 桌面已在移除旧 KG DLL 和链接源码后完成构建与真实谱面回归。原版对象控制器、部分着色器和整帧合成仍有宿主实现。

|项目|可调用的功能|
|---|---|
|KenomaGMK.Core|VSB 严格运行投影与源字节视图、VSC 音符、VSM 指令、VSP 图片及层声明、歌曲资源查找、BPM 分段、音乐速度与跳转、音符运动和命名/编号缓动|
|KenomaGMK.Runtime|MPF AST、内建函数、执行预算、脚本目录、60 Hz 播放与重建、回调淡化、CustomTimeline、剧情序列、星体、粒子和换肤状态|
|KenomaGMK.Graphics|SceneFrame 与绘制命令、Proxy 源矩形、透视及裁剪、VSP 图片姿态、字幕布局和 Glow pass 参数|
|KenomaGMK.SDL3|借用设备的 Shader、普通/实例化管线缓存、纹理与可调整尺寸的 Surface 组|
|KenomaGMK.Native、rust/kenoma-native|音符头尾批处理、不可变轨道快照和托管回退；Rust 还提供索引音符及解析/BPM 包 ABI|

构建、差分、性能与剩余验收项汇总见 [迁移验收记录](docs/DELIVERY.md)。

## 构建与测试

公共库以 net8.0 为基线。整套验证使用 .NET 10 SDK、.NET 8 和 10 运行时及稳定 Rust。

```sh
dotnet build KenomaGMK.sln -c Release
for suite in Core Runtime Graphics Native; do
  dotnet run --project "tests/$suite" -c Release --no-build
done
cargo test --manifest-path rust/kenoma-native/Cargo.toml
cargo test --manifest-path rust/kenoma-native/Cargo.toml --release -- --ignored --test-threads=1
```

通过 MSBuild 同步编译 Rust 可使用 `dotnet build -c Release -p:KenomaBuildNative=true`。各目标需要匹配的 Rust target 和链接器。在 macOS 上也可以指定动态库并强制执行托管与真实原生库的差分。Windows 和 Linux 应传入对应 RID 的 DLL 或 SO。

```sh
cargo build --manifest-path rust/kenoma-native/Cargo.toml --release
dotnet run --project tests/Native -c Release \
  -p:KenomaMotionLibrary="$PWD/rust/kenoma-native/target/release/libkenoma_native.dylib" -- --require-native
```

## 使用示例

```csharp
using KenomaGMK.Core;
using KenomaGMK.Runtime.Mpf;

var chart = VscReader.Load("example.vsc");
var bpm = new BpmMap(chart, 120, 0);
double seconds = bpm.Time(4);

var script = MpfScriptLanguage.Parse("::Main::\nvar n = 1 + 2;");
var context = new MpfScriptLanguage.Context();
context.Reset();
script.Run(context, "main");
```

需要实时判定、输入或音频的宿主实现 IMpfHost。MpfPlayback.Update 接受秒，Seek 在重建时抑制外部事件，Reset 开始新的播放。宿主负责实现 Invoke 时遵守 AllowExternalEffects。字体、原版图像和音频由宿主提供。

## 集成、Shader 与验证

将固定的 KenomaGMK 提交放在 ThirdParty/KenomaGMK，通过相对 ProjectReference 构建。可直接应用针对两个实际工作树的完整补丁。详见 [KG 接入](docs/integration/KUROAKI_GIMMICK.md) 和 [NVS 接入](docs/integration/NULLIFIED_VS.md)。

SDL3 项目嵌入预编译的 Proxy Shader。运行 `python3 tools/build_proxy_shaders.py` 重建 SPIR-V，使用 `--check` 对照记录的工具版本及编译参数，验证源内容、字节码与绑定。MSBuild 参数 `-p:KenomaCompileShaders=true` 可在构建时执行。宿主负责设备创建、目标纹理和提交命令。

Apple M4 Pro 的 Metal 与 Vulkan 均通过离屏像素测试。NVS 的 34 张夹具帧、3 张实际谱面帧，以及 KG 的一张 1280×720 预览帧与各自基线逐字节一致。两个移动宿主都通过 iOS/Android ARM64 的托管 Compile 目标。原生库还交叉构建了 Windows、Linux 及移动目标。详见 [平台验证表](docs/PLATFORMS.md) 和 [图形验证记录](docs/GRAPHICS_AUDIT.md)。

运动基准使用两个 Release 动态库、同一批 4096 个输入，交替每组 100 次，预热后取 20 组中位数。新旧结果逐字节相同，本机测得 KG 52.45 µs/批，KenomaGMK 53.19 µs/批。两个 10000 音符场景还记录了 CPU 提交、fence 完成读回、Draw Call 和分配。详见 [帧性能对照](docs/PERFORMANCE.md)。[基准脚本](benchmarks/motion.py)

迁移决策及剩余依赖见 [源码审计](docs/SOURCE_AUDIT.md)、[差异表](docs/IMPLEMENTATION_DIFF.md)、[修复清单](docs/BUGFIX_INVENTORY.md)、[架构](docs/ARCHITECTURE.md) 和 [迁移计划](docs/MIGRATION_PLAN.md)。KG 派生部分保留 [WTFPL v2](licenses/KuroakiGimmick-LICENSE)。NVS 衍生部分保留其来源和原权利状态，未为其另行指定许可证。
