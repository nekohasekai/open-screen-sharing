using System.Diagnostics;
using GoLibsharing = Io.Nekohasekai.Libsharing.Libsharing;
using GoLogHandler = Io.Nekohasekai.Libsharing.ILogHandler;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed class LibsharingLog : GoLogHandler
{
    private static readonly LibsharingLog Instance = new();

    private LibsharingLog()
    {
    }

    public static void Install() => GoLibsharing.SetLogHandler(Instance, -4);

    public static void Warning(string message) => Instance.Log(4, message);

    public static void Error(string message) => Instance.Log(8, message);

    public void Log(int level, string message)
    {
        var prefix = level switch
        {
            < 0 => "DEBUG",
            < 4 => "INFO",
            < 8 => "WARN",
            _ => "ERROR",
        };
        Trace.WriteLine($"[libsharing/{prefix}] {message}");
    }
}
