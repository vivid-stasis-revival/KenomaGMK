# 本机验证范围

## 目标框架

- KenomaGMK 公共库与四个测试入口：`net10.0`
- KG 桌面、Shader Baker、Switch、测试与辅助工具：`net10.0`
- KG Android / iOS：`net10.0-android` / `net10.0-ios`
- NVS 桌面、测试与工具：`net10.0`
- NVS Android / iOS：`net10.0-android` / `net10.0-ios`

## 平台矩阵

|目标|实际执行|验证边界|
|---|---|---|
|macOS ARM64|KenomaGMK Core/Runtime/Graphics/Native Release 构建与测试；Rust 动态库真实差分；KG JIT 与 NativeAOT 成品实际运行；NVS macOS 私有运行时成品实际运行；Metal 离屏与宿主截图|Apple M4 Pro。Vulkan 在本机加载失败（`SDL_HINT_GPU_DRIVER vulkan unsupported`，无 MoltenVK），本轮未取得 Vulkan 像素结果|
|macOS x64|此前完成的 Rust x86_64-apple-darwin 交叉验证|本轮未运行 Intel Mac 或 x64 宿主|
|Linux ARM64 / x64|此前用 GNU 交叉链接器与 cargo-zigbuild 生成 ELF|本轮未运行 Linux 宿主或 GPU|
|Windows x64 / ARM64|此前 MinGW/GNU-LLVM 交叉构建与 Wine 中 DXC 转换|本轮未运行 Windows 宿主或 D3D12 实机|
|iOS ARM64|用与本机 Xcode 26.2 匹配的 .NET iOS 26.2 workload 构建 `ios-arm64`；资产打包后 ad-hoc 签名并生成 IPA；`codesign` 报告 `Signature=adhoc`、无 TeamIdentifier|没有实机安装、正式分发签名或播放验证|
|Android ARM64|用 Homebrew .NET 的 android workload、NDK 29 与 build-tools 36.1.0 构建 APK；资产写入并 zipalign 校验|keystore 存在但本轮没有签名密码，产物未签名；没有刷写设备、安装或运行|
|Switch|此前读取并验证 SwitchShaderPack 兼容包|CI 已移除 Switch NRO 构建；platform/switch 代码保留，未在设备上验证|

macOS ARM64 上，KenomaGMK 的四个测试入口均以 Release 执行；Native 在 `--require-native` 下使用真实 `libkenoma_native.dylib`。KG 的四个 Rust/音频自测使用 `kg_native_core.dylib` 与 `kenoma_native.dylib`，未把 KG Timeline 切换到公共库。KenomaGMK 与 KG 已推送到各自远端，NVS 未推送；本轮未运行远端 GitHub Actions，bridge 命令已在本地复现通过。
