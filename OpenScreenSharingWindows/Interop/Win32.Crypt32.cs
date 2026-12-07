using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static unsafe partial class Win32
{
    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CryptProtectData(
        DataBlob* dataIn,
        char* description,
        DataBlob* entropy,
        void* reserved,
        void* prompt,
        uint flags,
        DataBlob* dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CryptUnprotectData(
        DataBlob* dataIn,
        char** description,
        DataBlob* entropy,
        void* reserved,
        void* prompt,
        uint flags,
        DataBlob* dataOut);
}
