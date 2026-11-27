# 本机验证范围

|目标|实际执行|验证边界|
|---|---|---|
|macOS ARM64|.NET Release、Rust、独立宿主 Debug 构建；Apple M4 Pro 上的 SDL3 Metal 与 Vulkan 离屏 Proxy；真实宿主快照|Vulkan 在此机器使用其 macOS 实现。帧集与结果见 GRAPHICS_AUDIT.md|
|macOS x64|Rust x86_64-apple-darwin Release 和 Rosetta 下运行 Rust 单元测试|未在 Intel Mac 运行两个完整应用|
|Linux ARM64 / x64|用 GNU aarch64 交叉链接器和 cargo-zigbuild 生成对应 ELF 原生库|未运行 Linux 宿主或 GPU|
|Windows x64 / ARM64|MinGW x64 与 Rust aarch64-pc-windows-gnullvm + Zig 分别生成 PE32+ DLL；DXC 编译 Proxy DXIL|未运行 Windows 宿主或 D3D12。ARM64 MSVC SDK 下载失败，使用 GNU-LLVM 替代验证|
|iOS ARM64|aarch64-apple-ios 原生库、iOS 专用 MSL；两份移动宿主的 Compile 目标|没有实机安装、最终签名、metallib 或播放验证|
|Android ARM64|NDK 29 + cargo-ndk 构建 AArch64 ELF；两份移动宿主的 Compile 目标|KG 移动编译副本使用 NVS 本地 SDL3 的 Java/原生输入；没有刷写设备、运行 APK 或证明驱动表现|
|Switch|读取并验证 SwitchShaderPack 兼容包；对照 SDL shim 与构建配置|未编译或在设备上验证公共引擎|

macOS ARM64 对 Core、Runtime、Graphics、Native 四个测试入口执行了 NativeAOT 发布与运行，其中 Native 从真实 Rust 动态库执行。该结果不代表整款宿主通过 AOT。CI 文件描述后续干净机器的构建协议；本次没有推送或运行远端工作流。
