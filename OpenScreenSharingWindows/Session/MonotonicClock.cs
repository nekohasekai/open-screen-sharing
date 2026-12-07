using System.Diagnostics;

namespace Io.Nekohasekai.ScreenSharing.Session;

public static class MonotonicClock
{
    public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
}
