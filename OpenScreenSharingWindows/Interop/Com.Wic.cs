using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Io.Nekohasekai.ScreenSharing.Interop;

[GeneratedComInterface]
[Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70")]
internal unsafe partial interface IWICImagingFactory
{
    IWICBitmapDecoder CreateDecoderFromFilename(char* fileName, Guid* vendor, uint desiredAccess, int metadataOptions);

    IWICBitmapDecoder CreateDecoderFromStream(nint stream, Guid* vendor, int metadataOptions);
}

[GeneratedComInterface]
[Guid("9edde9e7-8dee-47ea-99df-e6faf2ed44bf")]
internal partial interface IWICBitmapDecoder
{
    uint QueryCapability(nint stream);

    void Initialize(nint stream, int cacheOptions);

    Guid GetContainerFormat();

    nint GetDecoderInfo();

    void CopyPalette(nint palette);

    nint GetMetadataQueryReader();

    nint GetPreview();

    uint GetColorContexts(uint count, nint colorContexts);

    nint GetThumbnail();

    uint GetFrameCount();

    IWICBitmapSource GetFrame(uint index);
}

[GeneratedComInterface]
[Guid("00000120-a8f2-4877-ba0a-fd2b6645fb94")]
internal unsafe partial interface IWICBitmapSource
{
    void GetSize(out uint width, out uint height);

    Guid GetPixelFormat();

    void GetResolution(out double dpiX, out double dpiY);

    void CopyPalette(nint palette);

    void CopyPixels(void* rect, uint stride, uint bufferSize, byte* buffer);
}
