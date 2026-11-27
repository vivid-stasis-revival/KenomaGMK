# Shader 启动、持久化与发布

## 宿主调用和所有权

引擎的 Proxy 来源为 assets/shaders/source 下两份 GLSL。glslc 离线输出 main 入口 SPIR-V，片元阶段使用 set 2 的采样器和 set 3 的 uniform。KG 的 GameMaker GLSL 保留原来的宏展开、布局与零除防护。桌面发布通过构建机的 baker 把实际分发的内置及素材 shader 写成 KSP1，每个文件含一个阶段、源码 SHA-256、SPIR-V、参数类型/字节偏移和有序 sampler 名。NVS 使用原有的 SPIR-V 与 Native/catalog.json。该目录记录了 43 个原版及别名片元的参数和纹理约定。

KG GpuDevice 在窗口或离屏设备建立后登记 KSP1，并按模式创建阶段对象；设备销毁时释放。Shader 复用登记的阶段，拥有自己创建的动态阶段和配对管线。相同顶点/片元组合的普通与实例化布局仍由 SpritePipelineCache 按描述处理。外部 GLSL 通过 KG 前端生成 SPIR-V 后调用共享后端。旧 KMSH/KGSP 仍由原兼容读取入口处理；Switch 继续使用原专用包。

NVS GpuRenderer 用同一 ShaderLibrary 准备 UI、菜单、Surface 和原版效果，借用宿主设备。Startup 会创建登记的原版片元，PrewarmPipelines 决定是否同时创建这些效果的图形管线。必需的 UI 管线在设备初始化时创建。OnDemand 将可延后的效果与 Proxy 推迟到首次需要。已有渲染调用中没有检出必须预建的 compute pipeline。

## 配置与 API

默认读取应用目录的 kenoma.json，也可通过 KENOMA_SHADER_CONFIG 指定独立的配置文件。宿主也可以显式构造 ShaderCompilationOptions，指定可写的绝对 CacheDirectory。SetMode 调整后续准备策略，设备和已创建对象的生命周期仍由调用方控制。

```json
{
  "ShaderCompilation": {
    "Mode": "Startup",
    "PersistentCache": true,
    "PrewarmPipelines": true
  }
}
```

ShaderLibrary.Prepare 接受 SPIR-V、阶段、目标格式及绑定描述，校验 main 的阶段并返回代码。MSL 的入口为 main0。可订阅 StagePrepared，读取 Hits、Misses、MemoryHits、DiskHitRate、LastDuration、CacheBytes；Clear 清理实例及磁盘缓存，force 参数重新准备单项。清理缓存不会使已提交的 GPU 资源失效。磁盘条目包含键和内容的 SHA-256，同目录临时文件写完后原子替换。跨进程互斥与目录级清理共用锁。禁用磁盘缓存仍可使用内存缓存。当前编译选项固定，参与构建的宏反映在输入字节码中。

## 后端与依赖

Vulkan 将输入字节直接交给 SDL。D3D12 使用随包 SDL_shadercross、SPIRV-Cross 和 DXC 生成 DXIL。Metal 使用 SDL_shadercross 生成 MSL，再由 SDL 和系统 Metal 创建 GPU Shader。Mac 分发相应 CPU 架构的动态库；iOS 使用静态归档和 __Internal，并通过应用的 SDL3 解析 SDL 符号。运行时不调用 xcrun 或 dxc 命令行程序。已归档原生依赖的来源、大小和摘要见 runtime-dependencies.json。

Metal 缓存命中节省转译；每个新设备仍需创建 Shader 和管线。Apple 提供 MTLBinaryArchive，SDL 3.4.18 的公开图形管线创建接口没有传入或导出该归档的选项。当前持久化层只存 MSL。系统的驱动缓存由系统管理。[Apple MTLBinaryArchive](https://developer.apple.com/documentation/metal/mtlbinaryarchive) · [SDL_CreateGPUGraphicsPipeline](https://wiki.libsdl.org/SDL3/SDL_CreateGPUGraphicsPipeline)

## 实测

Apple M4 Pro 上，两个独立 NVS Debug 进程先后使用同一空缓存目录。原版效果准备阶段的日志分别为 161.21 ms 和 17.12 ms。初始化统计从 0 次磁盘命中、48 次转换变为 48 次磁盘命中、0 次转换，缓存合计 125806 B。两个进程的 GPU 检查均通过 52 项。这些时间只覆盖原版效果准备阶段，不含整个应用启动。Metal 与 Vulkan（通过 MoltenVK）的独立离屏用例验证了 Startup、OnDemand、管线复用、遮罩与混合像素。

Graphics 的 --shader-cache <临时目录> 用例覆盖首次、跨实例命中、单阶段变更、强制重建、条目截断、清空、切换模式和仅内存缓存。KG macOS ARM64 NativeAOT 成品在设备上建立 48 个 GPU Shader；同一动态曲绘谱面截图与迁移前逐字节相同。Windows x64 在 Wine 中真实调用随包 SDL_shadercross 与 DXC，将 Proxy 片元转换为 5000 B DXIL 容器。Windows ARM64 仅检查构建和依赖符号；两个 Windows 架构均未在 D3D12 真机运行。移动端仅验证构建和包内容。

## 全包大小（字节）

|目标 / 测量格式|原版|接入后|
|---|---:|---:|
|KG Windows x64，依赖已装 .NET 的完整 publish 目录|321037758|340702467|
|KG Windows ARM64，同协议|319914952|344642285|
|KG Linux x64，同协议|335332497|335517518|
|KG Linux ARM64，同协议|333624391|333809412|
|KG Intel macOS，同协议|328231179|332189696|
|KG macOS ARM64，原生 AOT 完整 ZIP|293759045|294901014|
|NVS Android ARM64，含游戏数据 APK|2920728745|2920052577|
|NVS iOS ARM64，含游戏数据 ad-hoc IPA|2941699055|2942770328|

桌面目录列以 KG 旧集成补丁重建的基线与新集成在同机用 Release、相同 RID、framework-dependent、无 apphost 发布，累计所有文件。它们不包含另行安装的系统 .NET。Windows 的主要增量是 DXC 与 DXIL 库；Vulkan 使用 SPIR-V 无需调用这些库。Apple ARM64 ZIP 列为实际历史成品和重构后成品。移动端基线是已有分发物；新 APK 为签名前测量，旧 APK 已签名；旧 IPA 还跨越了其他宿主改动。上述移动端差额不能全部归因于 shader。尚无 Windows/Linux/iOS/Android 的实机冷、热启动数据。
