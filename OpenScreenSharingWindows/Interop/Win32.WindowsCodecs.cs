using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static partial class Win32
{
    [LibraryImport("windowscodecs.dll")]
    public static partial int WICConvertBitmapSource(in Guid destinationFormat, IWICBitmapSource source, out IWICBitmapSource converted);
}
