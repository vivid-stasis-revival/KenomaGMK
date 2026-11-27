# KenomaGMK 迁移验收记录

## 依赖与交付

五个公共 .NET 项目位于 src，Rust crate 位于 rust/kenoma-native，图形资源位于 assets/shaders。引擎正常构建和运行均无需访问宿主源码或程序集。两份完整迁移补丁见 [KG](integration/kg-complete.patch) 与 [NVS](integration/nvs-complete.patch)。

NVS 桌面独立副本通过移除 KG 源码链接、DLL、相邻目录和旧引用检查后的构建。已核对产物目录、依赖清单及程序集元数据。KG 可保留旧 API 类型作为公共实现的转发层。两个原始宿主未直接打补丁。子模块测试在临时本地 Git 仓库中创建快照，递归克隆到干净消费者，使用 ProjectReference 构建并执行 MPF 与真实原生库探针。交付工作树本身未提交或推送。

## 可复核的行为证据

|范围|输入与检查|结果|
|---|---|---|
|二进制谱面|NVS 工作树 805 份 VSB 的全部模型字段，KG 严格投影|NVS 无损视图全部一致；KG 原/新 783 份通过，22 份同因拒绝|
|文本与资源|KG Samples、NVS VSC/VSM、VSP 图片/字幕、BPM 与跳转|保留单位、显式扩展、异常策略和排序；NVS 合法注释修复见 CORE_AUDIT.md|
|脚本与轨道|KG 185 项 MPF 检查，NVS 游玩检查、六张自制谱 1926 个采样时点|118770 次基础轨道值比较一致；三张 MPF 谱的 963 帧及两张图片谱的 642 帧另有逐字节对照|
|原版对象|NVS EffectChecks 的 274 张谱、29 个对象；另外对 endblip 销毁及 Astellion 火花边界做旧版复现|新夹具保留同拍后生成的实例，按回调出生时刻判断火花抑制|
|图形|NVS 52 项 GPU 检查、34 张夹具图、3 张真实谱面图；KG 一张 1280×720 预览图|同宿主前后基线逐字节一致；独立的 stopmotion 长押回归只改变经原版证实的端帽角像素|
|原生|Rust 单测和大输入压力用例；宿主桥接|KG 真库验证解析、BPM、31 条缓动、同刻/回退、32768 次音符计算；独立库另做 8192 次音符差分|
|性能|同硬件、同协议、两端 warmed input；包括托管分配与 GPU 提交/读回|逐项目数字与限制见 PERFORMANCE.md、CORE_AUDIT.md、RUNTIME_AUDIT.md、GRAPHICS_AUDIT.md|

原 KG 的整套 Regression 在编辑器备份测试中仍断言沿用旧目录。隔离的原版与迁移副本在同一处失败；将用户数据定向到临时目录并跳过该组，剩余默认回归通过。此次没有为引擎迁移改动编辑器的保存策略。

## 尚未达到的总体验收项

原版对象逐帧控制、部分特效和场景合成仍在两个宿主中有专用实现。KG 与 NVS 在部分图片层相对于音符的时机有可定位差异，缺少可以裁决全部差异的同状态原版帧。整个仓库的行为覆盖不能由现有图像样本外推。尚不能宣布两端的完整原版引擎已经只需维护一处。

桌面 Metal/Vulkan 与各目标原生库构建记录、特殊平台 shader 包和设备验证边界见 PLATFORMS.md。Windows D3D12、Android/iOS、Switch 仍缺对应设备上的完整游玩验证。GPU 时间戳、所有 pass 的数量与驱动 pipeline 编译时间尚未测量。详细剩余项见 MIGRATION_PLAN.md。
