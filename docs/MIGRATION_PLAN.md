# 接入与验收

## 已验证的接入

KG 和 NVS 各自维护一份相对 ProjectReference 接入补丁。在与审计基线相同的源码工作树中使用 [KG 步骤](integration/KUROAKI_GIMMICK.md) 或 [NVS 步骤](integration/NULLIFIED_VS.md)。NVS 的目标基线包含未提交的移动项目与 LiveMpf 等源码，单独检出其最后一个提交不能还原这些输入。

NVS 普通桌面构建直接引用 KenomaGMK，已移除 CheckKuroakiRuntime、到旧 KG DLL 的 HintPath 和独立 MPF 源码链接。离线重建原版目录时，工具通过 KENOMA_DECLARATION_ASSETS 读取本地声明包。普通构建使用生成后随宿主维护的目录。已用独立目录重建 30 个对象和 9 份 RoomFX，两份生成的 C# 目录均与原工作树逐字节一致。

## 可以移除的实现

以下删除范围指应用并验证补丁后的宿主。旧公开类型如有外部调用者，应保留补丁里的转发层。

|宿主|已由公共代码接管|仍属于宿主的部分|
|---|---|---|
|KG|谱面托管解码、声明式缓动、Custom 基础轨道、MPF 解释与区间/延迟调度、图片姿态、字幕、音乐路由、剧情文本和立绘计算|编辑器与工程历史、编辑模型映射、预览状态、音频播放、文件选择及原版对象专用呈现|
|NVS|KuroakiGimmick.dll 引用、外部 MpfScriptLanguage.cs 链接、Custom 的 KG Session/Timeline 依赖、旧 VSB 二进制循环、MPF 公共函数和调度、公共场景命令|RhythmSession、玩家判定及窗口、资源解析适配、宿主 UI、原版 NativeEffectTimeline 中仍有专用控制器|
|两端图形|公共的 Proxy 裁剪、几何和管线缓存，已接入的 Texture/Surface 生命周期、着色器包读取、Glow pass 参数|设备和窗口创建、swapchain、提交与帧同步；专用滤镜、场景排序和未验证平台的发布配置|

## 剩余验收边界

1. 为原版对象专用控制器建立逐对象清单。KG 的 NativeGimmickRenderer 与 NVS NativeEffectTimeline.Behaviors 仍处理部分相同对象；需要在同一舞台、状态和随机输入下比较生成命令。
2. 将原版 RoomFX、反馈及后处理按绑定和实际目标逐项接入。现有黄金帧验证各宿主迁移前后的稳定性；跨宿主同场景的完整对照仍有缺口。
3. 保留交互式 Interlude 的确认输入和离线阅读时长策略，继续验证 HOM 回放、暂停恢复与 GPU 历史。历史 Crimson ENCORE 对照须重捕获。
4. 对移动端签名、资产包、Switch 原生运行及 D3D12 真机完成验证。现有编译及桌面 GPU 证据见 PLATFORMS.md。
5. 已有同机 KG 两组 10000 音符场景的 Draw Call、提交时间、读回、分配及采样峰值。还需 GPU 时间戳、Render Pass 与驱动管线编译计数，并复核长押场景记录与提交的 P50 增幅。见 PERFORMANCE.md。
