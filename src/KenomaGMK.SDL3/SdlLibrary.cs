namespace KenomaGMK.SDL3;

// 静态链接 SDL 的 iOS 宿主从进程镜像解析符号；其它宿主使用平台动态库。
internal static class SdlLibrary
{
#if KENOMA_STATIC_SDL
    internal const string Name = "__Internal";
#else
    internal const string Name = "SDL3";
#endif
}
