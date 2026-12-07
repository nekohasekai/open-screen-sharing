using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static unsafe partial class Win32
{
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SetCurrentProcessExplicitAppUserModelID(string appId);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial char** CommandLineToArgvW(string commandLine, out int count);

    [LibraryImport("shell32.dll")]
    public static partial int SHGetKnownFolderPath(in Guid folder, uint flags, nint token, out char* path);

    [LibraryImport("shell32.dll")]
    public static partial int SHDoDragDrop(nint window, nint dataObject, nint dropSource, uint effects, out uint effect);

    [LibraryImport("shell32.dll")]
    public static partial int SHCreateStdEnumFmtEtc(uint count, FormatEtc* formats, out nint enumerator);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nuint SHGetFileInfoW(string path, uint attributes, ShFileInfo* info, uint size, uint flags);

    [LibraryImport("shell32.dll")]
    public static partial int SHGetImageList(int list, in Guid iid, out nint imageList);
}
