namespace Io.Nekohasekai.ScreenSharing.Session;

public enum VideoCodec
{
    H264,
    Hevc,
}

public sealed record VideoFormat(VideoCodec Codec, IReadOnlyList<byte[]> ParameterSets, int Bands, int CanvasHeight, bool IsHDR);
