using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Io.Nekohasekai.ScreenSharing.App;

public static unsafe class WindowExtensions
{
    private const nuint MinimumSizeSubclassId = 0x4F53_4D4Eu;

    public static double DpiScale(this Window window) => Win32.GetDpiForWindow(WindowNative.GetWindowHandle(window)) / 96.0;

    public static void BringToFront(this Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        if (Win32.IsIconic(hwnd))
        {
            _ = Win32.ShowWindow(hwnd, Win32.SwRestore);
        }
        window.Activate();
        _ = Win32.SetForegroundWindow(hwnd);
    }

    public static void SetMinimumSize(this Window window, double minWidth, double minHeight)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var handle = GCHandle.Alloc(new MinimumSize(minWidth, minHeight));
        _ = Win32.SetWindowSubclass(hwnd, &MinimumSizeSubclassProc, MinimumSizeSubclassId, (nuint)GCHandle.ToIntPtr(handle));
        window.Closed += (_, _) =>
        {
            _ = Win32.RemoveWindowSubclass(hwnd, &MinimumSizeSubclassProc, MinimumSizeSubclassId);
            handle.Free();
        };
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint MinimumSizeSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint subclassId, nuint referenceData)
    {
        if (message == Win32.WmGetMinMaxInfo)
        {
            var size = (MinimumSize)GCHandle.FromIntPtr((nint)referenceData).Target!;
            var scale = Win32.GetDpiForWindow(hwnd) / 96.0;
            var info = (MinMaxInfo*)lParam;
            info->MinTrackSize.X = Math.Max(info->MinTrackSize.X, (int)Math.Round(size.Width * scale));
            info->MinTrackSize.Y = Math.Max(info->MinTrackSize.Y, (int)Math.Round(size.Height * scale));
        }
        return Win32.DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private sealed record MinimumSize(double Width, double Height);
}
