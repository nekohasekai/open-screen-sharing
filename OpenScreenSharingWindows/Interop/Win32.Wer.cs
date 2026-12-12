using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static unsafe partial class Win32
{
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int WerRegisterRuntimeExceptionModule(string path, nint* context);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int WerUnregisterRuntimeExceptionModule(string path, nint* context);
}
