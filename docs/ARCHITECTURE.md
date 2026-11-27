# 引擎边界

Core 可独立读取谱面、转换时间和求缓动。Runtime 可单独驱动 MPF。IMpfHost 提供拍数、函数分派、重建、错误报告和 tick 结束通知。MpfPlayback 实例由一条线程驱动。Update 补齐 60 Hz tick，相同时间不重复提交；Seek 重放时禁止外部副作用，Reset 开始新的播放。接入者须区分可重建的模拟状态和已提交的游戏结果。

Graphics.Scene.SceneFrame 承载 Proxy、Sprite、RoomLayer、矩形、文字、Surface 及多阶段 Shader 描述；NVS 帧在其上增加宿主所需的演出和音频状态。SDL3 的 ProxyShaders 在渲染线程上借用宿主设备，拥有自己的 shader，需在设备销毁前释放。它不提交 command buffer。窗口、同步、swapchain 与目标纹理由宿主管理。SpritePipelineCache 复用普通和实例化管线；Texture2D 与 SurfaceGroup 按设备管理，扩容失败释放本次创建的候选对象。设备重建时，宿主在释放旧设备前处置资源，并针对新设备重新创建缓存。完整场景的 pass 排序和提交仍在宿主中。

Native 使用顺序布局的批量 ABI。托管入口固定输入与输出仅持续一次调用，缺少兼容库可用托管公式。使用 Cargo 的目标 triple 构建后把目标动态库路径传给 KenomaMotionLibrary 以随宿主复制。iOS 静态链接与 Switch 打包需分别接入验证。

CustomTimeline 在加载阶段解析作用域、默认值、继承端点、回调和预算；Get/基础轨道采样不执行宿主副作用。NVS 的实时 MPF 通过 IMpfHost 读取判定、输入及轨道；KG 离线采样通过同一播放时钟记录可重放值。音频运输与判定提交仍由宿主决定。
