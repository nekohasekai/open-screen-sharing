using System.Runtime.InteropServices;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed unsafe class Framebuffer : RefCounted<Framebuffer>
{
    private nint _buffer;

    public Framebuffer(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"framebuffer size {width}x{height}");
        }
        BytesPerRow = checked(((width * 4) + 63) & ~63);
        nuint totalBytes = checked((nuint)BytesPerRow * (nuint)height);
        void* allocated = NativeMemory.AlignedAlloc(totalBytes, 64);
        NativeMemory.Clear(allocated, totalBytes);
        Width = width;
        Height = height;
        _buffer = (nint)allocated;
    }

    public int Width { get; }
    public int Height { get; }
    public int BytesPerRow { get; }
    public nint BaseAddress => Volatile.Read(ref _buffer);

    internal PixelRegion Bounds => new(0, 0, Width, Height);

    internal FramebufferVersion? Version { get; set; }

    internal void CopyFrom(Framebuffer source, PixelRegion region)
    {
        region = region.Intersect(Bounds).Intersect(source.Bounds);
        byte* destination = (byte*)BaseAddress;
        byte* origin = (byte*)source.BaseAddress;
        if (region.IsEmpty || destination == null || origin == null)
        {
            return;
        }
        long offset = (long)region.Left * 4;
        long rowBytes = (long)region.Width * 4;
        for (int row = region.Top; row < region.Bottom; row++)
        {
            Buffer.MemoryCopy(
                origin + (long)row * source.BytesPerRow + offset,
                destination + (long)row * BytesPerRow + offset,
                rowBytes,
                rowBytes);
        }
    }

    protected override void Free(bool finalizing)
    {
        nint address = Interlocked.Exchange(ref _buffer, 0);
        if (address != 0)
        {
            NativeMemory.AlignedFree((void*)address);
        }
    }
}

internal sealed class FramebufferVersion(long number, PixelRegion changed, FramebufferVersion? previous)
{
    private FramebufferVersion? _previous = previous;

    public long Number { get; } = number;
    public PixelRegion Changed { get; } = changed;

    public void Forget()
    {
        Volatile.Write(ref _previous, null);
    }

    public static PixelRegion? ChangedBetween(FramebufferVersion? first, FramebufferVersion? second)
    {
        if (first is null || second is null)
        {
            return null;
        }
        var (older, newer) = first.Number <= second.Number ? (first, second) : (second, first);
        PixelRegion changed = default;
        for (FramebufferVersion? version = newer; !ReferenceEquals(version, older); version = Volatile.Read(ref version._previous))
        {
            if (version is null || version.Number < older.Number)
            {
                return null;
            }
            changed = changed.Union(version.Changed);
        }
        return changed;
    }
}

internal readonly record struct PixelRegion(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Right <= Left || Bottom <= Top;

    public static PixelRegion Enclosing(Rect rect) =>
        rect.IsEmpty
            ? default
            : new((int)Math.Floor(rect.Left), (int)Math.Floor(rect.Top), (int)Math.Ceiling(rect.Right), (int)Math.Ceiling(rect.Bottom));

    public PixelRegion Union(PixelRegion other) =>
        IsEmpty ? other
        : other.IsEmpty ? this
        : new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    public PixelRegion Intersect(PixelRegion other) =>
        new(Math.Max(Left, other.Left), Math.Max(Top, other.Top), Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));
}
