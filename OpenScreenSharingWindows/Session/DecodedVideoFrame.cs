namespace Io.Nekohasekai.ScreenSharing.Session;

public readonly record struct FrameTiming(double Arrival, double Capture, double? Composed);

public sealed record DecodedVideoFrame(VideoImage[] Strips, int CanvasHeight, FrameTiming Timing)
{
    public void Release()
    {
        foreach (VideoImage strip in Strips)
        {
            strip.Release();
        }
    }
}
