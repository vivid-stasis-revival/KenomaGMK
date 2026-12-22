# KENOMAGMK

**Cross-Platform Gimmick Runtime & Rendering Engine**

*One implementation. Multiple hosts. No more parallel realities.*

---

## 关于 KenomaGMK

KenomaGMK 是一个独立的、跨平台的 Gimmick 运行时与渲染引擎，诞生于 **Kuroaki/Gimmick** 的编辑器预览系统与 **NullifiedVS** 的实时游玩系统。

在此之前，两个项目共享着相似的技术基础，却逐渐演化出了各自的实现。相同的功能需要维护两次，相同的问题可能需要修复两次，而一次看似无害的修改，又可能让两个项目走向不同的结果。

这显然不是一种值得继续维持的工程结构。

于是，KenomaGMK 诞生了。

它将原本散落于不同宿主中的谱面解析、脚本执行、时间轴、运动计算、资源管理及渲染逻辑重新收束到一个独立的工程中，使编辑器与游戏能够基于同一套运行时工作。

**编辑器与游戏可以拥有不同的目的，但没有理由拥有两套不同的现实。**

KenomaGMK 不属于某一个编辑器，也不属于某一个游戏。它是两者之下的公共基础设施，同时也为未来的其他宿主提供接入能力。

目前，Kuroaki/Gimmick 与 NullifiedVS 的独立宿主工作树均已通过 `ProjectReference` 接入 KenomaGMK，并运行公共的 CustomTimeline、MPF、资源读取及渲染组件。

## 设计理念

- **Single Source of Truth**：同一种 Gimmick 行为应当只有一份权威实现，而不是依靠多个项目之间的人肉同步。
- **Host Independence**：引擎不关心宿主是编辑器、游戏，还是某个尚未诞生的项目。
- **Deterministic Playback**：相同的输入、时间与运行状态，应当尽可能产生相同的结果。
- **Cross-Platform by Design**：跨平台不是开发结束之后的补救措施，而是架构本身的一部分。
- **Native Where Necessary**：使用托管代码维持清晰的工程结构，在确实需要性能的地方引入 Rust 原生实现。
- **Verification over Assumption**：能够编译不代表能够运行，能够运行也不代表行为正确。一切应当由测试、差分与实际输出证明。

## Architecture

KenomaGMK 采用模块化架构，将数据、运行时、图形描述、GPU 后端与原生计算分离。

| 模块                   | 职责                                                         |
| ---------------------- | ------------------------------------------------------------ |
| **KenomaGMK.Core**     | VSB 严格运行投影与源字节视图、VSC 音符、VSM 指令、VSP 图像及层声明、歌曲资源查找、BPM 分段、音乐速度与跳转、音符运动、命名及编号缓动 |
| **KenomaGMK.Runtime**  | MPF AST、内建函数、执行预算、脚本目录、60 Hz 播放与状态重建、回调淡化、CustomTimeline、剧情序列、星体、粒子及换肤状态 |
| **KenomaGMK.Graphics** | SceneFrame、绘制命令、Proxy 源矩形、透视与裁剪、VSP 图像姿态、字幕布局及 Glow Pass 参数 |
| **KenomaGMK.SDL3**     | 基于宿主设备的 Shader 管理、普通与实例化渲染管线缓存、纹理及可调整尺寸的 Surface 组 |
| **KenomaGMK.Native**   | 原生运动计算接口、音符头尾批处理、不可变轨道快照及托管回退   |
| **rust/kenoma-native** | Rust 原生计算实现、索引音符处理、谱面解析及 BPM 数据包 ABI   |

宿主负责输入、音频、游戏判定、设备生命周期与最终命令提交。

KenomaGMK 负责让 Gimmick 按照它应有的方式运行。

两者之间的边界应当清晰，而不是通过不断复制代码来维持一种虚假的独立性。

## Build & Test

公共托管库以 `net10.0` 为基础目标框架。

完整验证环境使用：

- .NET 10 SDK
- .NET 10 Runtime
- Stable Rust Toolchain
- 对应目标平台的 Rust target 与链接器

### 构建托管组件

```bash
dotnet build KenomaGMK.sln -c Release
```

### 执行托管测试

```bash
for suite in Core Runtime Graphics Native; do
    dotnet run --project "tests/$suite" -c Release --no-build
done
```

### 执行 Rust 测试

```bash
cargo test --manifest-path rust/kenoma-native/Cargo.toml

cargo test --manifest-path rust/kenoma-native/Cargo.toml \
    --release -- --ignored --test-threads=1
```

### 联合构建

可以通过 MSBuild 在构建托管组件的同时编译 Rust 原生库：

```bash
dotnet build -c Release -p:KenomaBuildNative=true
```

各目标平台需要安装匹配的 Rust target，并提供相应的链接环境。

### 原生差分测试

KenomaGMK 保留托管实现作为原生计算的回退路径。原生实现不仅需要能够运行，还需要通过与托管实现的行为差分。

以 macOS 为例：

```bash
cargo build \
    --manifest-path rust/kenoma-native/Cargo.toml \
    --release

dotnet run --project tests/Native -c Release \
    -p:KenomaMotionLibrary="$PWD/rust/kenoma-native/target/release/libkenoma_native.dylib" \
    -- --require-native
```

Windows 与 Linux 使用对应 RID 的 DLL 或 SO 文件。

`--require-native` 用于强制验证真实原生库，避免测试因自动回退至托管实现而产生无意义的通过结果。

## Usage

KenomaGMK 的公共组件可以独立使用，无需启动完整的编辑器或游戏。

```csharp
using KenomaGMK.Core;
using KenomaGMK.Runtime.Mpf;

var chart = VscReader.Load("example.vsc");
var bpm = new BpmMap(chart, 120, 0);

double seconds = bpm.Time(4);

var script = MpfScriptLanguage.Parse(
    "::Main::\nvar n = 1 + 2;"
);

var context = new MpfScriptLanguage.Context();

context.Reset();
script.Run(context, "main");
```

### Runtime Host

需要实时判定、输入或音频交互的宿主应实现 `IMpfHost`。

- `MpfPlayback.Update` 接收以秒为单位的时间。
- `Seek` 用于播放位置跳转与状态重建，并在重建期间抑制外部事件。
- `Reset` 用于开始一次新的播放。
- 宿主实现 `Invoke` 时必须遵守 `AllowExternalEffects`。

时间可以被重新定位，运行状态可以被重新构建，但已经发生的外部事件不应该因为一次 Seek 而被毫无节制地重复执行。

字体、原版图像、音频及其他宿主专属资源由宿主自行提供。

## Integration

推荐通过 Git Submodule 管理 KenomaGMK，并将其固定于明确的提交版本：

```text
ThirdParty/
└── KenomaGMK/
```

宿主通过相对 `ProjectReference` 引用所需模块。

Kuroaki/Gimmick 与 NullifiedVS 均提供针对实际工作树的完整集成补丁。

公共功能的修复与扩展应尽可能发生在 KenomaGMK，而不是重新流入各个宿主并形成新的分叉实现。

否则，我们只是换了一个地方继续制造技术债务。

## Shaders & Rendering

### HUD 与判定反馈的透明度（6222）

- 普通 HUD（分数、底栏、曲名、难度、判定统计、PACE）使用 `SceneFrame.FixedHudAlpha`，无论在代理内还是固定层绘制。旧接口 `Policy.FadeFixedHudWithUiAlpha` 默认开启，不能用它判断连击或即时判定。
- 即时判定与连击使用 `SceneFrame.FeedbackAlpha`。如宿主掌握当前 `global.fade_in_track`，将它作为 0/1 写入 `Globals["fade_in_track"]`；未提供时使用对象定义的 `fadeInTrack`、组件及进场回调状态。回调时间取自 `SceneFrame.Events`，单位毫秒。
- 离线时间轴用 `FixedHudOpacity(seconds)` 和 `FeedbackOpacity(seconds)`。走 `PrepareFrame` + `RenderPipeline` 时，独立反馈 pass 已应用透明度，勿再乘一次。绘制阶段和透明度是独立的。

`KenomaGMK.SDL3` 默认分发 Proxy SPIR-V。KG 和 NVS 在设备初始化之后使用公共库转换后端代码并复用磁盘缓存。配置、缓存层级和实测包体见 [Shader 启动与缓存](docs/SHADER_STARTUP.md)。

Startup 模式会创建内置 Shader 与可静态确定的图形管线；动态谱面 Shader 仍按需创建并单独分类。设置 `KENOMA_SHADER_DIAGNOSTICS=1` 可在两个宿主启动完成与退出时打印真实计数，包括磁盘/内存命中、GPU Shader、管线创建与启动后意外创建。

Shader 的运行时分发与开发阶段编译相互分离，避免将可提前完成的工作无条件推迟至应用运行期间。

重新构建 SPIR-V：

```bash
python3 tools/build_proxy_shaders.py
```

验证 Shader 源内容、字节码、资源绑定，以及记录的工具版本与编译参数：

```bash
python3 tools/build_proxy_shaders.py --check
```

也可以通过 MSBuild 启用 Shader 构建：

```bash
dotnet build -c Release -p:KenomaCompileShaders=true
```

KenomaGMK 借用由宿主创建的 SDL3 GPU Device，管理自身所需的 Shader、渲染管线、纹理与 Surface。

设备创建、目标纹理与最终命令提交仍由宿主控制。

引擎没有必要为了绘制几个对象，就顺手接管整个应用程序。

## Performance

KenomaGMK 的目标不是通过牺牲行为一致性来制造漂亮的性能数字。

首先保证结果正确，其次才讨论它究竟有多快。

运动计算基准使用两个 Release 动态库、同一批 4096 个输入，交替执行每组 100 次调用，并在预热后取 20 组结果的中位数。

测试平台：Apple M4 Pro。

| Implementation  | Median / Batch |
| --------------- | -------------: |
| Kuroaki/Gimmick |       52.45 µs |
| KenomaGMK       |       53.19 µs |

两套实现的计算结果逐字节一致。

本次测试中，KenomaGMK 并未超过原实现的速度，但在完成独立模块化之后，仍维持了接近原实现的计算性能。

此外，针对两个 10,000 音符场景，还记录了以下指标：

- CPU 命令提交耗时
- GPU Fence 完成及读回耗时
- Draw Call 数量
- 内存分配情况

完整数据见《帧性能对照》及相关基准脚本。

不隐藏性能回退，也不将架构重构强行包装成性能优化。

数字是什么，就是什么。

## Migration & Verification

关于迁移过程、宿主接入、差分测试、平台兼容性以及尚未完成的验收工作，请参阅以下记录：

- [交接记录](docs/HANDOFF.md)
- [迁移验收记录](docs/DELIVERY.md)
- [平台验证表](docs/PLATFORMS.md)
- [图形验证记录](docs/GRAPHICS_AUDIT.md)
- [帧性能对照](docs/PERFORMANCE.md)
- [Shader 启动与缓存](docs/SHADER_STARTUP.md)
- [剩余迁移计划](docs/MIGRATION_PLAN.md)

KenomaGMK 并不意味着两个宿主的所有差异都应该被消除。

恰恰相反，它的存在是为了让真正属于宿主的差异得以保留，同时消除那些本不应该存在的重复实现。


KenomaGMK 自有代码使用 [WTFPL v2](LICENSE)。第三方来源与许可见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
