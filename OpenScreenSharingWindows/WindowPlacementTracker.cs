using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Io.Nekohasekai.ScreenSharing;

internal sealed class WindowPlacementTracker(
    Window window,
    string preferenceKey,
    double defaultWidthDips,
    double defaultHeightDips,
    double minWidthDips,
    double minHeightDips)
{
    private const int MdtEffectiveDpi = 0;

    private RectInt32? _restoredBounds;
    private bool _isMaximized;
    private bool _pendingMaximize;
    private RectInt32? _lastDisplayOuterBounds;
    private ulong _lastDisplayId;
    private bool _isLoaded;

    private AppWindow AppWindow => window.AppWindow;

    public void Restore()
    {
        RestorePlacement();
        AppWindow.Changed += OnAppWindowChanged;
    }

    public void OnLoaded()
    {
        _isLoaded = true;
        if (_pendingMaximize)
        {
            _pendingMaximize = false;
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.Maximize();
            }
        }
    }

    public void Close()
    {
        try
        {
            Track();
        }
        catch
        {
        }
        Save();
        AppWindow.Changed -= OnAppWindowChanged;
    }

    private void RestorePlacement()
    {
        var saved = PreferenceStore.Shared.Value(preferenceKey, MainWindowJsonContext.Default.MainWindowPlacement);
        if (saved is { Width: > 0, Height: > 0 })
        {
            if (ResolveDisplayArea(saved) is { } displayArea)
            {
                var work = displayArea.WorkArea;
                var scale = GetDisplayDpiScale(displayArea);
                var minWidthPx = Math.Min((int)Math.Round(minWidthDips * scale), work.Width);
                var minHeightPx = Math.Min((int)Math.Round(minHeightDips * scale), work.Height);
                var width = Math.Clamp(saved.Width, minWidthPx, work.Width);
                var height = Math.Clamp(saved.Height, minHeightPx, work.Height);

                var intersectsWork =
                    saved.X < (long)work.X + work.Width &&
                    (long)saved.X + saved.Width > work.X &&
                    saved.Y < (long)work.Y + work.Height &&
                    (long)saved.Y + saved.Height > work.Y;
                var x = intersectsWork
                    ? Math.Clamp(saved.X, work.X, work.X + work.Width - width)
                    : work.X + ((work.Width - width) / 2);
                var y = intersectsWork
                    ? Math.Clamp(saved.Y, work.Y, work.Y + work.Height - height)
                    : work.Y + ((work.Height - height) / 2);

                var restored = new RectInt32(x, y, width, height);
                AppWindow.MoveAndResize(restored);
                _restoredBounds = restored;
                _isMaximized = saved.IsMaximized;
                _pendingMaximize = saved.IsMaximized;
                _lastDisplayOuterBounds = displayArea.OuterBounds;
                _lastDisplayId = displayArea.DisplayId.Value;
                return;
            }
        }

        var defaultDisplay = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var defaultScale = defaultDisplay is not null ? GetDisplayDpiScale(defaultDisplay) : window.DpiScale();
        var widthPx = (int)Math.Round(defaultWidthDips * defaultScale);
        var heightPx = (int)Math.Round(defaultHeightDips * defaultScale);
        if (defaultDisplay is not null)
        {
            var work = defaultDisplay.WorkArea;
            var width = Math.Min(widthPx, work.Width);
            var height = Math.Min(heightPx, work.Height);
            var restored = new RectInt32(
                work.X + ((work.Width - width) / 2),
                work.Y + ((work.Height - height) / 2),
                width,
                height);
            AppWindow.MoveAndResize(restored);
            _restoredBounds = restored;
            _lastDisplayOuterBounds = defaultDisplay.OuterBounds;
            _lastDisplayId = defaultDisplay.DisplayId.Value;
        }
        else
        {
            AppWindow.Resize(new SizeInt32(widthPx, heightPx));
        }
    }

    private static DisplayArea? ResolveDisplayArea(MainWindowPlacement placement)
    {
        var areas = DisplayArea.FindAll();
        if (placement.DisplayId != 0)
        {
            for (var i = 0; i < areas.Count; i++)
            {
                if (areas[i].DisplayId.Value == placement.DisplayId)
                {
                    return areas[i];
                }
            }
        }
        if (placement.DisplayWidth > 0 && placement.DisplayHeight > 0)
        {
            for (var i = 0; i < areas.Count; i++)
            {
                var outer = areas[i].OuterBounds;
                if (outer.X == placement.DisplayX &&
                    outer.Y == placement.DisplayY &&
                    outer.Width == placement.DisplayWidth &&
                    outer.Height == placement.DisplayHeight)
                {
                    return areas[i];
                }
            }
            var displayRect = new RectInt32(placement.DisplayX, placement.DisplayY, placement.DisplayWidth, placement.DisplayHeight);
            if (DisplayArea.GetFromRect(displayRect, DisplayAreaFallback.Nearest) is { } nearestDisplay)
            {
                return nearestDisplay;
            }
        }
        if (placement.Width > 0 && placement.Height > 0)
        {
            var savedRect = new RectInt32(placement.X, placement.Y, placement.Width, placement.Height);
            if (DisplayArea.GetFromRect(savedRect, DisplayAreaFallback.Nearest) is { } nearest)
            {
                return nearest;
            }
        }
        return DisplayArea.Primary;
    }

    private double GetDisplayDpiScale(DisplayArea displayArea)
    {
        var monitor = Win32Interop.GetMonitorFromDisplayId(displayArea.DisplayId);
        if (monitor != 0 && Win32.GetDpiForMonitor(monitor, MdtEffectiveDpi, out var dpiX, out _) == 0 && dpiX > 0)
        {
            return dpiX / 96.0;
        }
        return window.DpiScale();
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
        if (AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }
        if (presenter.State == OverlappedPresenterState.Minimized)
        {
            return;
        }
        _isMaximized = presenter.State == OverlappedPresenterState.Maximized;
        if (presenter.State == OverlappedPresenterState.Restored)
        {
            var size = AppWindow.Size;
            if (size.Width > 0 && size.Height > 0)
            {
                var pos = AppWindow.Position;
                _restoredBounds = new RectInt32(pos.X, pos.Y, size.Width, size.Height);
            }
        }
        if (DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest) is { } display)
        {
            _lastDisplayOuterBounds = display.OuterBounds;
            _lastDisplayId = display.DisplayId.Value;
        }
    }

    private void Save()
    {
        if (_restoredBounds is not { Width: > 0, Height: > 0 } bounds)
        {
            return;
        }
        var display = _lastDisplayOuterBounds ?? default;
        var placement = new MainWindowPlacement(
            bounds.X,
            bounds.Y,
            bounds.Width,
            bounds.Height,
            _isMaximized,
            display.X,
            display.Y,
            display.Width,
            display.Height,
            _lastDisplayId);
        PreferenceStore.Shared.Set(preferenceKey, placement, MainWindowJsonContext.Default.MainWindowPlacement);
    }
}

internal sealed record MainWindowPlacement(
    int X,
    int Y,
    int Width,
    int Height,
    bool IsMaximized,
    int DisplayX,
    int DisplayY,
    int DisplayWidth,
    int DisplayHeight,
    ulong DisplayId);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MainWindowPlacement))]
internal sealed partial class MainWindowJsonContext : JsonSerializerContext;
