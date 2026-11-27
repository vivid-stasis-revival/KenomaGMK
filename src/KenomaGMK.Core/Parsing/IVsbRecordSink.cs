namespace KenomaGMK.Core;

/// <summary>
/// 接收 VSB 解码结果的同步接口。字段先于所属音符，事件先于所属块；
/// 解析失败时宿主应丢弃本次尚未发布的结果。Offset 是相对文件开头的标记字节位置。
/// </summary>
public interface IVsbRecordSink : INoteRecordSink
{
    /// <summary>接收对象块的一条轨道记录，起止值与拍数保持文件精度。</summary>
    void AddMod(int offset, float beat, float duration, byte ease, float from, float to, byte id, sbyte proxy);
    /// <summary>接收对象块的一条逐帧回调声明，区间单位为拍。</summary>
    void AddCallback(int offset, float begin, float end, string name);
    /// <summary>结束对象块并接收最终的 proxy 数与对象名。</summary>
    void EndBlock(int offset, byte proxies, string name);
}
