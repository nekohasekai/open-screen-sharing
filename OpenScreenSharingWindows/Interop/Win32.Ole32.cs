using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static unsafe partial class Win32
{
    public const uint CowaitDispatchWindowMessages = 0x8;
    public const uint CowaitDispatchCalls = 0x10;

    [LibraryImport("ole32.dll")]
    public static partial int CoInitializeEx(nint reserved, uint flags);

    [LibraryImport("ole32.dll")]
    public static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    public static partial int OleInitialize(nint reserved);

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [LibraryImport("ole32.dll")]
    public static partial int CoWaitForMultipleObjects(uint flags, uint timeout, uint count, nint* handles, out uint index);

    [LibraryImport("ole32.dll")]
    public static partial int CoWaitForMultipleHandles(uint flags, uint timeout, uint count, nint* handles, out uint index);

    [LibraryImport("ole32.dll")]
    public static partial void ReleaseStgMedium(StgMedium* medium);
}
