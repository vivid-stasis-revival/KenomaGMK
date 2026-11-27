namespace KenomaGMK.Core;

/// <summary>接收文件顺序的音符。扩展字段先于所属音符交付；文本格式沿用协议偏移 0。</summary>
public interface INoteRecordSink
{
    /// <summary>记录下一个音符的一个带类型字段，同键字段可能出现多次。</summary>
    void AddField(int offset, byte key, byte type, object value);
    /// <summary>结束当前音符并接收其单精度毫秒值。</summary>
    void EndNote(int offset, float timeMs, byte type, byte lane);
}
