using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static unsafe partial class Win32
{
    [LibraryImport("shlwapi.dll")]
    public static partial nint SHCreateMemStream(byte* initial, uint size);

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SHCreateStreamOnFileEx(string file, uint mode, uint attributes, [MarshalAs(UnmanagedType.Bool)] bool create, nint template, out nint stream);
}
