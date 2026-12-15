using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.Model;

public static class AppDirectory
{
    private const uint InvalidFileSize = 0xFFFFFFFF;
    private const int NoError = 0;

    private static readonly string PortableData = Path.Combine(AppContext.BaseDirectory, "data");

    public static bool IsPortable { get; } = Directory.Exists(PortableData);

    public static string Data
    {
        get
        {
            if (IsPortable)
            {
                Directory.CreateDirectory(PortableData);
                return PortableData;
            }
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenScreenSharing");
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    public static string Caches
    {
        get
        {
            var caches = Path.Combine(Data, "Caches");
            Directory.CreateDirectory(caches);
            return caches;
        }
    }

    public static string Drops => Path.Combine(Caches, "Drops");

    public static string Drags => Path.Combine(Caches, "Drags");

    public static string CursorThemeImports => Path.Combine(Caches, "CursorThemeImports");

    public static string RemoteCursors => Path.Combine(Caches, "RemoteCursors");

    public static string Updates => Path.Combine(Caches, "Updates");

    public static long CacheSize() => DirectoryAllocatedSize(new DirectoryInfo(Caches));

    public static void ClearCaches() => DeleteContents(Caches);

    public static void DeleteContents(string directory)
    {
        var root = new DirectoryInfo(directory);
        if (!root.Exists)
        {
            return;
        }
        foreach (var entry in root.EnumerateFileSystemInfos())
        {
            DeleteEntry(entry);
        }
    }

    public static void DeleteQuietly(string path)
    {
        try
        {
            FileSystemInfo entry = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (entry.Exists)
            {
                DeleteEntry(entry);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static void CleanTemporaryTransfers()
    {
        DeleteQuietly(Drops);
        DeleteQuietly(Drags);
        DeleteQuietly(CursorThemeImports);
    }

    private static long DirectoryAllocatedSize(DirectoryInfo directory)
    {
        try
        {
            return directory.EnumerateFileSystemInfos()
                .Where(entry => (entry.Attributes & FileAttributes.ReparsePoint) == 0)
                .Sum(entry => entry is DirectoryInfo subDirectory ? DirectoryAllocatedSize(subDirectory) : FileAllocatedSize((FileInfo)entry));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static long FileAllocatedSize(FileInfo file)
    {
        var low = Win32.GetCompressedFileSizeW(file.FullName, out var high);
        return low != InvalidFileSize || Marshal.GetLastPInvokeError() == NoError ? ((long)high << 32) | low : 0;
    }

    private static void DeleteEntry(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            entry.Delete();
            return;
        }
        if (entry is DirectoryInfo directory)
        {
            foreach (var child in directory.EnumerateFileSystemInfos())
            {
                DeleteEntry(child);
            }
            if ((directory.Attributes & FileAttributes.ReadOnly) != 0)
            {
                directory.Attributes &= ~FileAttributes.ReadOnly;
            }
            directory.Delete(false);
            return;
        }
        if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }
        entry.Delete();
    }
}
