using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;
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

public enum VideoMatrix
{
    Rgb,
    Bt709,
    Bt2020,
    Bt601,
    Fcc,
    Smpte240M,
}

public sealed unsafe class VideoImage : RefCounted<VideoImage>
{
    internal readonly record struct PlaneLayout(int Offset, int Stride, int Width, int Height);

    private readonly VideoTexturePool? _pool;

    public int Width { get; }
    public int Height { get; }
    public int BitDepth { get; }
    public bool IsFullRange { get; }
    public VideoTransfer Transfer { get; }
    public VideoPrimaries Primaries { get; }
    public VideoMatrix Matrix { get; }

    internal ID3D11Texture2D? Texture { get; private set; }
    internal Format DxgiFormat { get; }
    internal int TextureWidth { get; }
    internal int TextureHeight { get; }
    internal nint DevicePointer { get; }

    internal nint SoftwareBaseAddress { get; private set; }
    internal PlaneLayout[] Planes { get; }

    internal VideoImage(
        in SsavVideoFrame raw,
        bool isHdr,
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
        Transfer = raw.AvColorTrc switch
        {
            NativeAv.ColorTrcSmpte2084 => VideoTransfer.Pq,
            NativeAv.ColorTrcAribStdB67 => VideoTransfer.Hlg,
            NativeAv.ColorTrcReserved0 or NativeAv.ColorTrcUnspecified => isHdr ? VideoTransfer.Pq : VideoTransfer.Srgb,
            _ => VideoTransfer.Srgb,
        };
        Primaries = raw.AvColorPrimaries switch
        {
            NativeAv.ColorPrimariesBt2020 => VideoPrimaries.Bt2020,
            NativeAv.ColorPrimariesSmpte431 or NativeAv.ColorPrimariesSmpte432 => VideoPrimaries.DisplayP3,
            NativeAv.ColorPrimariesBt709
                or NativeAv.ColorPrimariesBt470M
                or NativeAv.ColorPrimariesBt470Bg
                or NativeAv.ColorPrimariesSmpte170M
                or NativeAv.ColorPrimariesSmpte240M => VideoPrimaries.Srgb,
            NativeAv.ColorPrimariesReserved0 or NativeAv.ColorPrimariesUnspecified => isHdr ? VideoPrimaries.DisplayP3 : VideoPrimaries.Srgb,
            _ => VideoPrimaries.DisplayP3,
        };
        Matrix = raw.AvColorspace switch
        {
            NativeAv.ColorMatrixRgb => VideoMatrix.Rgb,
            NativeAv.ColorMatrixBt709 => VideoMatrix.Bt709,
            NativeAv.ColorMatrixBt2020Ncl or NativeAv.ColorMatrixBt2020Cl => VideoMatrix.Bt2020,
            NativeAv.ColorMatrixBt470Bg or NativeAv.ColorMatrixSmpte170M => VideoMatrix.Bt601,
            NativeAv.ColorMatrixFcc => VideoMatrix.Fcc,
            NativeAv.ColorMatrixSmpte240M => VideoMatrix.Smpte240M,
            _ => Transfer != VideoTransfer.Srgb || Primaries == VideoPrimaries.Bt2020 ? VideoMatrix.Bt2020 : VideoMatrix.Bt709,
        };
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
