using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Io.Nekohasekai.ScreenSharing;

internal sealed class WindowPlacementTracker(
    Window window,
    double defaultWidthDips,
    double defaultHeightDips,
    double minWidthDips,
    double minHeightDips)
{
    private const string PreferenceKey = "mainWindowPlacement";
    private const int MdtEffectiveDpi = 0;
    private const uint EddGetDeviceInterfaceName = 1;

    private RectInt32 _restoredBounds;
    private bool _isMaximized;
    private bool _pendingMaximize;
    private bool _isLoaded;

    private AppWindow AppWindow => window.AppWindow;

    public void Restore()
    {
        var saved = PreferenceStore.Shared.Value(PreferenceKey, MainWindowJsonContext.Default.MainWindowPlacement) is { Width: > 0, Height: > 0 } placement
            ? placement
            : null;
        DisplayArea display;
        if (saved is null)
        {
            display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        }
        else if (FindMonitor(saved.Monitor) is { } monitor)
        {
            display = monitor;
            saved = saved with
            {
                X = saved.X - saved.MonitorX + monitor.OuterBounds.X,
                Y = saved.Y - saved.MonitorY + monitor.OuterBounds.Y,
            };
        }
        else
        {
            display = DisplayArea.GetFromRect(new RectInt32(saved.X, saved.Y, saved.Width, saved.Height), DisplayAreaFallback.Nearest);
        }
        var work = display.WorkArea;
        _ = Win32.GetDpiForMonitor(Win32Interop.GetMonitorFromDisplayId(display.DisplayId), MdtEffectiveDpi, out var dpi, out _);
        var scale = dpi / 96.0;
        var width = Math.Clamp(
            saved?.Width ?? (int)Math.Round(defaultWidthDips * scale),
            Math.Min((int)Math.Round(minWidthDips * scale), work.Width),
            work.Width);
        var height = Math.Clamp(
            saved?.Height ?? (int)Math.Round(defaultHeightDips * scale),
            Math.Min((int)Math.Round(minHeightDips * scale), work.Height),
            work.Height);

        int x, y;
        if (saved is not null &&
            saved.X < (long)work.X + work.Width &&
            (long)saved.X + saved.Width > work.X &&
            saved.Y < (long)work.Y + work.Height &&
            (long)saved.Y + saved.Height > work.Y)
        {
            x = Math.Clamp(saved.X, work.X, work.X + work.Width - width);
            y = Math.Clamp(saved.Y, work.Y, work.Y + work.Height - height);
        }
        else
        {
            x = work.X + ((work.Width - width) / 2);
            y = work.Y + ((work.Height - height) / 2);
        }
        _restoredBounds = new RectInt32(x, y, width, height);
        AppWindow.MoveAndResize(_restoredBounds);
        _isMaximized = _pendingMaximize = saved?.IsMaximized == true;
        AppWindow.Changed += OnAppWindowChanged;
    }

    public void OnLoaded()
    {
        _isLoaded = true;
        if (_pendingMaximize)
        {
            _pendingMaximize = false;
            ((OverlappedPresenter)AppWindow.Presenter).Maximize();
        }
    }

    public void Close()
    {
        Track();
        AppWindow.Changed -= OnAppWindowChanged;
        var display = DisplayArea.GetFromRect(_restoredBounds, DisplayAreaFallback.Nearest);
        PreferenceStore.Shared.Set(
            PreferenceKey,
            new MainWindowPlacement(
                _restoredBounds.X,
                _restoredBounds.Y,
                _restoredBounds.Width,
                _restoredBounds.Height,
                _isMaximized,
                MonitorPath(display),
                display.OuterBounds.X,
                display.OuterBounds.Y),
            MainWindowJsonContext.Default.MainWindowPlacement);
    }

    private static DisplayArea? FindMonitor(string path)
    {
        if (path.Length == 0)
        {
            return null;
        }
        var areas = DisplayArea.FindAll();
        for (var i = 0; i < areas.Count; i++)
        {
            if (MonitorPath(areas[i]) == path)
            {
                return areas[i];
            }
        }
        return null;
    }

    private static unsafe string MonitorPath(DisplayArea display)
    {
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        var device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        return Win32.GetMonitorInfoW(Win32Interop.GetMonitorFromDisplayId(display.DisplayId), ref info) &&
               Win32.EnumDisplayDevicesW(info.DeviceName, 0, ref device, EddGetDeviceInterfaceName)
            ? new string(device.DeviceId)
            : "";
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (_isLoaded && !_pendingMaximize &&
            (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange))
        {
            Track();
        }
    }

    private void Track()
    {
        switch (((OverlappedPresenter)AppWindow.Presenter).State)
        {
            case OverlappedPresenterState.Restored:
                _isMaximized = false;
                _restoredBounds = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
                break;
            case OverlappedPresenterState.Maximized:
                _isMaximized = true;
                break;
        }
    }
}

internal sealed record MainWindowPlacement(
    int X,
    int Y,
    int Width,
    int Height,
    bool IsMaximized,
    string Monitor = "",
    int MonitorX = 0,
    int MonitorY = 0);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MainWindowPlacement))]
internal sealed partial class MainWindowJsonContext : JsonSerializerContext;
