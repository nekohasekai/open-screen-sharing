using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Io.Nekohasekai.ScreenSharing.Session;

[InlineArray(3)]
internal struct SsavPlanePointers
{
    private nint _element;
}

[InlineArray(3)]
internal struct SsavPlaneStrides
{
    private int _element;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SsavVideoFrame
{
    public nint D3D11Texture;
    public uint D3D11Subresource;
    public uint DxgiFormat;
    public SsavPlanePointers Planes;
    public SsavPlaneStrides Strides;
    public int PlaneCount;
    public int Width;
    public int Height;
    public int TextureWidth;
    public int TextureHeight;
    public int BitDepth;
    public int ChromaShiftX;
    public int ChromaShiftY;
    public int AvColorRange;
    public int AvColorPrimaries;
    public int AvColorTrc;
    public int AvColorspace;
}

internal static unsafe partial class NativeAv
{
    private const string LibraryName = "screensharing_av";

    public const int Ok = 0;
    public const int NeedMoreData = 1;
    public const int ErrInvalidArgument = -1;
    public const int ErrOutOfMemory = -2;
    public const int ErrCodecUnsupported = -3;
    public const int ErrDecodeFailed = -4;
    public const int ErrBufferTooSmall = -5;
    public const int ErrHardwareUnavailable = -6;

    public const int CodecHevc = 1;
    public const int CodecH264 = 2;

    public const int ColorRangeFull = 2;

    public const int ColorPrimariesReserved0 = 0;
    public const int ColorPrimariesBt709 = 1;
    public const int ColorPrimariesUnspecified = 2;
    public const int ColorPrimariesBt470M = 4;
    public const int ColorPrimariesBt470Bg = 5;
    public const int ColorPrimariesSmpte170M = 6;
    public const int ColorPrimariesSmpte240M = 7;
    public const int ColorPrimariesBt2020 = 9;
    public const int ColorPrimariesSmpte431 = 11;
    public const int ColorPrimariesSmpte432 = 12;

    public const int ColorTrcReserved0 = 0;
    public const int ColorTrcUnspecified = 2;
    public const int ColorTrcSmpte2084 = 16;
    public const int ColorTrcAribStdB67 = 18;

    public const int ColorMatrixRgb = 0;
    public const int ColorMatrixBt709 = 1;
    public const int ColorMatrixFcc = 4;
    public const int ColorMatrixBt470Bg = 5;
    public const int ColorMatrixSmpte170M = 6;
    public const int ColorMatrixSmpte240M = 7;
    public const int ColorMatrixBt2020Ncl = 9;
    public const int ColorMatrixBt2020Cl = 10;

    [LibraryImport(LibraryName)]
    internal static partial int ssav_video_decoder_create(
        int codec,
        nint d3d11Device,
        [MarshalAs(UnmanagedType.Bool)] bool requireHardware,
        byte* lengthPrefixedParameterSets,
        int parameterSetsSize,
        out NativeVideoDecoder decoder);

    [LibraryImport(LibraryName)]
    internal static partial int ssav_video_decoder_decode(
        NativeVideoDecoder decoder,
        byte* lengthPrefixedNalUnits,
        int size,
        out SsavVideoFrame frame);

    [LibraryImport(LibraryName)]
    internal static partial void ssav_video_decoder_destroy(nint decoder);

    [LibraryImport(LibraryName)]
    internal static partial int ssav_audio_decoder_create(
        int sampleRate,
        int channels,
        byte* magicCookie,
        int magicCookieSize,
        out NativeAudioDecoder decoder);

    [LibraryImport(LibraryName)]
    internal static partial int ssav_audio_decoder_decode(
        NativeAudioDecoder decoder,
        byte* data,
        int size,
        float* interleavedSamples,
        int maxFrames,
        out int frames);

    [LibraryImport(LibraryName)]
    internal static partial void ssav_audio_decoder_destroy(nint decoder);

    public static string DescribeStatus(int status) => status switch
    {
        Ok => "ok",
        NeedMoreData => "need more data",
        ErrInvalidArgument => "invalid argument",
        ErrOutOfMemory => "out of memory",
        ErrCodecUnsupported => "codec unsupported",
        ErrDecodeFailed => "decode failed",
        ErrBufferTooSmall => "output buffer too small",
        ErrHardwareUnavailable => "D3D11 hardware decoding unavailable",
        _ => $"status {status}",
    };
}

internal sealed unsafe class NativeVideoDecoder() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
{
    public static int Create(int codec, nint d3d11Device, ReadOnlySpan<byte> lengthPrefixedParameterSets, bool requireHardware, out NativeVideoDecoder decoder)
    {
        fixed (byte* parameterSets = lengthPrefixedParameterSets)
        {
            return NativeAv.ssav_video_decoder_create(codec, d3d11Device, requireHardware, parameterSets, lengthPrefixedParameterSets.Length, out decoder);
        }
    }

    public int Decode(ReadOnlySpan<byte> lengthPrefixedNalUnits, out SsavVideoFrame frame)
    {
        fixed (byte* data = lengthPrefixedNalUnits)
        {
            return NativeAv.ssav_video_decoder_decode(this, data, lengthPrefixedNalUnits.Length, out frame);
        }
    }

    protected override bool ReleaseHandle()
    {
        NativeAv.ssav_video_decoder_destroy(handle);
        return true;
    }
}

internal sealed unsafe class NativeAudioDecoder() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
{
    private int _channels;

    public static NativeAudioDecoder Create(int sampleRate, int channels, ReadOnlySpan<byte> magicCookie)
    {
        int status;
        NativeAudioDecoder decoder;
        fixed (byte* cookie = magicCookie)
        {
            status = NativeAv.ssav_audio_decoder_create(sampleRate, channels, cookie, magicCookie.Length, out decoder);
        }
        if (status != NativeAv.Ok)
        {
            decoder.Dispose();
            throw new InvalidOperationException($"ssav_audio_decoder_create failed: {NativeAv.DescribeStatus(status)}");
        }
        decoder._channels = channels;
        return decoder;
    }

    public int Decode(ReadOnlySpan<byte> packet, Span<float> interleavedSamples)
    {
        fixed (byte* data = packet)
        fixed (float* samples = interleavedSamples)
        {
            int status = NativeAv.ssav_audio_decoder_decode(this, data, packet.Length, samples, interleavedSamples.Length / _channels, out int frames);
            return status == NativeAv.Ok ? frames : 0;
        }
    }

    protected override bool ReleaseHandle()
    {
        NativeAv.ssav_audio_decoder_destroy(handle);
        return true;
    }
}
