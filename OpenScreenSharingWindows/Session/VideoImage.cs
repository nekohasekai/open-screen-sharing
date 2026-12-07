using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Io.Nekohasekai.ScreenSharing.Session;

public enum VideoTransfer
{
    Srgb,
    Pq,
    Hlg,
}

public enum VideoPrimaries
{
    Srgb,
    DisplayP3,
    Bt2020,
}

public sealed unsafe class VideoImage : RefCounted<VideoImage>
{
    internal readonly record struct PlaneLayout(int Offset, int Stride, int Width, int Height);

    private readonly VideoTexturePool? _pool;

    public int Width { get; }
    public int Height { get; }
    public int BitDepth { get; }
    public bool IsFullRange { get; }
    public int ColorMatrix { get; }
    public VideoTransfer Transfer { get; }
    public VideoPrimaries Primaries { get; }

    internal ID3D11Texture2D? Texture { get; private set; }
    internal Format DxgiFormat { get; }
    internal int TextureWidth { get; }
    internal int TextureHeight { get; }
    internal nint DevicePointer { get; }

    internal nint SoftwareBaseAddress { get; private set; }
    internal PlaneLayout[] Planes { get; }

    internal VideoImage(
        in SsavVideoFrame raw,
        VideoTransfer transfer,
        VideoPrimaries primaries,
        VideoTexturePool? pool,
        ID3D11Texture2D? texture,
        nint softwareBaseAddress,
        PlaneLayout[] planes)
    {
        _pool = pool;
        Width = raw.Width;
        Height = raw.Height;
        BitDepth = raw.BitDepth;
        IsFullRange = raw.AvColorRange == NativeAv.ColorRangeFull;
        ColorMatrix = raw.AvColorspace;
        Transfer = transfer;
        Primaries = primaries;
        Texture = texture;
        DxgiFormat = (Format)raw.DxgiFormat;
        TextureWidth = raw.TextureWidth;
        TextureHeight = raw.TextureHeight;
        DevicePointer = pool?.DevicePointer ?? 0;
        SoftwareBaseAddress = softwareBaseAddress;
        Planes = planes;
    }

    protected override void Free(bool finalizing)
    {
        if (SoftwareBaseAddress != 0)
        {
            NativeMemory.AlignedFree((void*)SoftwareBaseAddress);
            SoftwareBaseAddress = 0;
        }
        if (Texture is { } texture && !finalizing)
        {
            Texture = null;
            _pool!.Recycle(texture, TextureWidth, TextureHeight, DxgiFormat);
        }
    }
}
