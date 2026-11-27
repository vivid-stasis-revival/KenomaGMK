#nullable enable
using System;

namespace KenomaGMK.SDL3;

/// <summary>在渲染线程管理一组同尺寸离屏资源。相同尺寸按需扩充；尺寸变化时先准备整组替代资源。</summary>
/// <typeparam name="T">宿主纹理包装或公共纹理。每个新槽必须独占一个资源。</typeparam>
public sealed class SurfaceGroup<T> : IDisposable
{
    private readonly Func<int, int, T> create;
    private readonly Action<T> release;
    private readonly Action<T>? beforeRelease;
    private T[] items = Array.Empty<T>();
    private bool disposed;

    /// <param name="create">创建指定像素尺寸的完整资源。若抛出异常，工厂必须自行释放本次调用的部分分配。</param>
    /// <param name="release">释放组独占的资源。必须可释放从未发布的候选资源，且不能抛出异常。</param>
    /// <param name="beforeRelease">可选的宿主队列清理，在切换或销毁已发布资源前执行；失败时保留旧组。</param>
    public SurfaceGroup(Func<int, int, T> create, Action<T> release, Action<T>? beforeRelease = null)
    {
        this.create = create ?? throw new ArgumentNullException(nameof(create));
        this.release = release ?? throw new ArgumentNullException(nameof(release));
        this.beforeRelease = beforeRelease;
    }

    /// <summary>已分配的像素宽度；无资源时为零。</summary>
    public int Width { get; private set; }
    /// <summary>已分配的像素高度；无资源时为零。</summary>
    public int Height { get; private set; }
    /// <summary>当前已分配的资源数。</summary>
    public int Count => items.Length;

    /// <summary>借用槽中的资源，直到下次尺寸变化或本组释放。</summary>
    public T this[int index] => items[index];

    /// <summary>保证至少有 count 个指定尺寸的资源。相同尺寸扩充时保留原槽内容。失败可重试。</summary>
    /// <param name="width">像素宽度，必须大于零。</param>
    /// <param name="height">像素高度，必须大于零。</param>
    /// <param name="count">所需槽数；尺寸变化时仅重新分配本次要求的数量。</param>
    public void Ensure(int width, int height, int count)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        bool sameSize = Width == width && Height == height;
        if (sameSize && items.Length >= count) return;

        var next = new T[count];
        int retained = sameSize ? items.Length : 0;
        Array.Copy(items, next, retained);
        int ready = retained;
        try
        {
            for (; ready < count; ready++) next[ready] = create(width, height);
            if (!sameSize && beforeRelease != null)
                foreach (var item in items) beforeRelease(item);
        }
        catch
        {
            for (int i = retained; i < ready; i++) release(next[i]);
            throw;
        }

        var previous = items;
        items = next;
        Width = width;
        Height = height;
        if (!sameSize)
            foreach (var item in previous) release(item);
    }

    /// <summary>清理宿主引用后释放全部槽；重复调用无副作用。</summary>
    public void Dispose()
    {
        if (disposed) return;
        if (beforeRelease != null)
            foreach (var item in items) beforeRelease(item);
        foreach (var item in items) release(item);
        items = Array.Empty<T>();
        Width = Height = 0;
        disposed = true;
    }
}
