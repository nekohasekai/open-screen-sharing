using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Io.Nekohasekai.ScreenSharing.Session;

[Flags]
public enum DecoderPixelFormats
{
    Yuv420FullRange = 1 << 0,
    Yuv420VideoRange = 1 << 1,
    Yuv420TenBit = 1 << 2,
    Yuv444FullRange = 1 << 3,
    Yuv444VideoRange = 1 << 4,
    Yuv444TenBitFullRange = 1 << 5,
}

public sealed class DecoderCapabilities
{
    private const int ProbeSize = 64;

    private const string MainParameterSets =
        "0000001840010c01ffff01600000030090000003000003001e928090" +
        "0000002642010101600000030090000003000003001ea0208105964a924cae0100000303e8000061a808" +
        "000000074401c172b42240";
    private const string MainFrame = "0000000c2801af1d80f7015bd6beccf0";

    private const string FullChromaParameterSets =
        "0000001740010c01ffff0408000003009e2800000300001eba0240" +
        "000000284201010408000003009e2800000300001e90041020b2dd49265780b4040000030004000003000420" +
        "000000084401c172860c0224";
    private const string FullChromaFrame = "0000000c2801af78ebaefbfe7557cb4f";

    private const string HdrParameterSets =
        "0000001740010c01ffff0408000003009c0800000300001e959809" +
        "000000294201010408000003009c0800000300001e900410209b2cacd24995e02d010000030001000003000108" +
        "000000084401c172860c4224";
    private const string HdrFrame = "0000000e2801af1380e668e3ff1cfc7f6cf0";

    private static readonly Guid HevcMainProfile = new("5b11d51b-2f4c-4452-bcc3-09f2a1160cc0");
    private static readonly (int Width, int Height)[] HardwareSizes = [(7680, 4320), (3840, 2160), (1920, 1080)];
    private const long SoftwarePixelRate = 1920L * 1080 * PixelRateFactor;
    private const long PixelRateFactor = 180;

    private static readonly Lazy<Task<DecoderCapabilities>> Computation = new(() => Task.Run(() => new DecoderCapabilities()));

    public static DecoderCapabilities Current => Computation.Value.GetAwaiter().GetResult();

    public static void Prepare() => _ = Computation.Value;

    public bool SupportsHevc { get; }
    public bool SupportsH264 { get; }
    public bool SupportsFullChroma { get; }
    public bool SupportsHdrDecode { get; }
    public long MaximumPixelRate { get; } = SoftwarePixelRate;
    public long FullChromaPixelRate { get; } = SoftwarePixelRate;

    // AVConference mode 7 picks 444f from {420f, 444f}, and 420f from {420f}, in HDR modes 0 and 3
    // (AVConference 2235.63.5.2, macOS 27.0.1 26A434, UUID 93D8C8C0-8B9C-3A5E-A47D-01B5FAF73E1B,
    // -[AVCMediaStreamNegotiator pickBestPixelFormatFromSet:forPayload:] 0x1c12e22a0..0x1c12e24bc,
    // _AVCPixelFormatPreferenceListIPadCompanion 0x1e577943c, _AVCPixelFormatPreferenceListIPadCompanionHDR 0x1e5779444;
    // AVConference 2260.14.1, macOS 27.2 26B5101f, UUID EDFB99EF-2F5E-35DD-8E63-089CBD102EFE,
    // -[AVCMediaStreamNegotiator pickBestPixelFormatFromSet:forPayload:] 0x1c0956090..0x1c09562ac,
    // _AVCPixelFormatPreferenceListIPadCompanion 0x1ec938d74, _AVCPixelFormatPreferenceListIPadCompanionHDR 0x1ec938d7c).
    public DecoderPixelFormats GetPixelFormats(ChromaSampling chroma, bool displaySupportsHdr)
    {
        DecoderPixelFormats formats = DecoderPixelFormats.Yuv420FullRange | DecoderPixelFormats.Yuv420VideoRange;
        if (chroma == ChromaSampling.Yuv420)
        {
            return formats;
        }
        if (SupportsFullChroma)
        {
            formats |= DecoderPixelFormats.Yuv444FullRange | DecoderPixelFormats.Yuv444VideoRange;
        }
        if (SupportsHdrDecode && displaySupportsHdr)
        {
            formats |= DecoderPixelFormats.Yuv444TenBitFullRange;
        }
        return formats;
    }

    private DecoderCapabilities()
    {
        try
        {
            SupportsH264 = CanOpenCodec(NativeAv.CodecH264);
            SupportsHevc = CanOpenCodec(NativeAv.CodecHevc);
        }
        catch (DllNotFoundException)
        {
            return;
        }
        if (!SupportsHevc || ScreenRenderer.CreateVideoDevice() is not { } device)
        {
            return;
        }
        using (device)
        {
            if (HardwareHevcMaximumSize(device) is not { } hardwareSize || !DecodesInHardware(device, MainParameterSets, MainFrame))
            {
                return;
            }
            MaximumPixelRate = (long)hardwareSize.Width * hardwareSize.Height * PixelRateFactor;
            SupportsFullChroma = true;
            FullChromaPixelRate = DecodesInHardware(device, FullChromaParameterSets, FullChromaFrame)
                ? MaximumPixelRate
                : Math.Min(MaximumPixelRate, SoftwarePixelRate);
            SupportsHdrDecode = DecodesInHardware(device, HdrParameterSets, HdrFrame);
        }
    }

    private static (int Width, int Height)? HardwareHevcMaximumSize(ID3D11Device device)
    {
        using ID3D11VideoDevice? videoDevice = device.QueryInterfaceOrNull<ID3D11VideoDevice>();
        if (videoDevice == null
            || videoDevice.CheckVideoDecoderFormat(HevcMainProfile, Format.NV12, out RawBool supported).Failure
            || !supported)
        {
            return null;
        }
        foreach ((int width, int height) in HardwareSizes)
        {
            var description = new VideoDecoderDescription
            {
                Guid = HevcMainProfile,
                SampleWidth = (uint)width,
                SampleHeight = (uint)height,
                OutputFormat = Format.NV12,
            };
            if (videoDevice.GetVideoDecoderConfigCount(description, out uint count).Success && count > 0)
            {
                return (width, height);
            }
        }
        return null;
    }

    private static bool CanOpenCodec(int codec)
    {
        int status = NativeVideoDecoder.Create(codec, 0, [], requireHardware: false, out NativeVideoDecoder decoder);
        decoder.Dispose();
        return status == NativeAv.Ok;
    }

    private static bool DecodesInHardware(ID3D11Device device, string parameterSetsHex, string frameHex)
    {
        int status = NativeVideoDecoder.Create(NativeAv.CodecHevc, device.NativePointer, Convert.FromHexString(parameterSetsHex), requireHardware: true, out NativeVideoDecoder decoder);
        using (decoder)
        {
            return status == NativeAv.Ok
                && decoder.Decode(Convert.FromHexString(frameHex), out SsavVideoFrame frame) == NativeAv.Ok
                && frame.D3D11Texture != 0
                && frame.Width == ProbeSize
                && frame.Height == ProbeSize;
        }
    }
}
