using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.App;

public static unsafe class FocusActivationGuard
{
    private const int WhCbt = 5;
    private const int HcbtSetFocus = 9;
    private const uint GaRootOwner = 3;

    public static void InstallOnCurrentThread()
    {
        _ = Win32.SetWindowsHookExW(WhCbt, &HookCallback, 0, Win32.GetCurrentThreadId());
    }

    // XAML ends every focus move in ::SetFocus on the island's input window without checking
    // that its top-level window is active (CFocusManager::UpdateFocus ->
    // CXamlIslandRoot::TrySetFocus -> InputFocusController::TrySetFocus), and its controls move
    // focus on their own after the window was deactivated, e.g. ListViewBaseItem on pointer
    // release, Selector on container prepare, ContentDialog on load.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint HookCallback(int code, nuint wParam, nint lParam)
    {
        if (code == HcbtSetFocus && wParam != 0)
        {
            var active = Win32.GetActiveWindow();
            if (active != 0 && Win32.GetAncestor((nint)wParam, GaRootOwner) != Win32.GetAncestor(active, GaRootOwner))
            {
                return 1;
            }
        }
        return Win32.CallNextHookEx(0, code, wParam, lParam);
    }
}
