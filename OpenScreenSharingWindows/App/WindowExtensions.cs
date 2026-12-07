using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Io.Nekohasekai.ScreenSharing.App;

public static unsafe class WindowExtensions
{
    private const nuint MinimumSizeSubclassId = 0x4F53_4D4Eu;

    public static double DpiScale(this Window window) => DpiScale(WindowNative.GetWindowHandle(window));

    private static double DpiScale(nint hwnd)
    {
        var dpi = hwnd == 0 ? 0 : Win32.GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    public static void BringToFront(this Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        if (hwnd != 0)
        {
            if (Win32.IsIconic(hwnd))
            {
                _ = Win32.ShowWindow(hwnd, Win32.SwRestore);
            }
            _ = Win32.SetForegroundWindow(hwnd);
        }
        window.Activate();
    }

    public static void SetMinimumSize(this Window window, double minWidth, double minHeight)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        if (hwnd == 0)
        {
            return;
        }
        var handle = GCHandle.Alloc(new MinimumSize(minWidth, minHeight));
        if (!Win32.SetWindowSubclass(hwnd, &MinimumSizeSubclassProc, MinimumSizeSubclassId, (nuint)GCHandle.ToIntPtr(handle)))
        {
            handle.Free();
            return;
        }
        window.Closed += (_, _) =>
        {
            _ = Win32.RemoveWindowSubclass(hwnd, &MinimumSizeSubclassProc, MinimumSizeSubclassId);
            if (handle.IsAllocated)
            {
                handle.Free();
            }
        };
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint MinimumSizeSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint subclassId, nuint referenceData)
    {
        if (message == Win32.WmGetMinMaxInfo && lParam != 0 && referenceData != 0 &&
            GCHandle.FromIntPtr((nint)referenceData).Target is MinimumSize size)
        {
            var scale = DpiScale(hwnd);
            var info = (MinMaxInfo*)lParam;
            info->MinTrackSize.X = Math.Max(info->MinTrackSize.X, (int)Math.Round(size.Width * scale));
            info->MinTrackSize.Y = Math.Max(info->MinTrackSize.Y, (int)Math.Round(size.Height * scale));
        }
        return Win32.DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private sealed record MinimumSize(double Width, double Height);
}
