using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static unsafe partial class Win32
{
    [LibraryImport("icu.dll", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint ureldatefmt_open(string locale, nint numberFormatToAdopt, int width, int capitalizationContext, int* status);

    [LibraryImport("icu.dll")]
    public static partial int ureldatefmt_format(nint formatter, double offset, int unit, char* result, int resultCapacity, int* status);

    [LibraryImport("icu.dll")]
    public static partial void ureldatefmt_close(nint formatter);

    [LibraryImport("icu.dll", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint ulistfmt_open(string locale, int* status);

    [LibraryImport("icu.dll")]
    public static partial int ulistfmt_format(nint formatter, char** strings, int* stringLengths, int stringCount, char* result, int resultCapacity, int* status);

    [LibraryImport("icu.dll")]
    public static partial void ulistfmt_close(nint formatter);
}
