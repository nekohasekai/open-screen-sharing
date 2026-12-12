using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Graphics;
using WinRT.Interop;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class SessionWindow : Window, ISessionToolbarActions
{
    private const double TitleBarHeight = 32;
    private const double MinimumTitleWidth = 160;
    private const double DefaultStageWidth = 1280;
    private const double DefaultStageHeight = 800;

    private const nuint SubclassId = 0x4F53_5357u;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint WmMove = 0x0003;
    private const uint WmSize = 0x0005;
    private const uint WmActivate = 0x0006;
    private const uint WmSetCursor = 0x0020;
    private const uint WmSysCommand = 0x0112;
    private const nuint ScMaximize = 0xF030;
    private const uint WmInputLangChange = 0x0051;
    private const uint WmDisplayChange = 0x007E;
    private const uint WmInput = 0x00FF;
    private const uint WmPowerBroadcast = 0x0218;
    private const uint WmEnterSizeMove = 0x0231;
    private const uint WmExitSizeMove = 0x0232;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmClipboardUpdate = 0x031D;
    private const nuint SizeMinimized = 1;
    private const nuint PbtPowerSettingChange = 0x8013;
    private const int EnumCurrentSettings = -1;

    private static readonly Guid GuidConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");
    private static readonly Guid ClsidTaskbarList = new("56fdf344-fd6d-11d0-958a-006097c9a090");
    private static ITaskbarList2? _taskbarList;

    private readonly nint _hwnd;
    private readonly WinKeyTarget _keyTarget;
    private GCHandle _selfHandle;
    private nint _powerNotification;

    private nint _monitor;
    private bool _isWindowActive;
    private bool _isMinimized;
    private bool _isClosed;
    private bool _capturesKeyboard;

    private RectInt32? _boundsBeforeFullScreen;

    private Guid? _handledPromptId;
    private SessionChoicePrompt? _handledChoicePrompt;
    private SessionFailure? _handledFailure;
    private bool _handledDisconnected;
    private bool _wantsCustomizeToolbar;

    public SessionWindow(SessionController controller)
    {
        Controller = controller;
        controller.OnClose = CloseWindow;
        InitializeComponent();

        Title = controller.Title;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        ConfigureTitleBar();
        RootGrid.FlowDirection = AppLanguage.FlowDirection;

        _hwnd = WindowNative.GetWindowHandle(this);
        _keyTarget = new WinKeyTarget(_hwnd, OnKeyEvent);

        Screen.Attach(
            controller,
            _hwnd,
            isWindowActive: () => _isWindowActive,
            canCaptureInput: () => !Dialogs.IsOpen && !KeyShortcuts.Shared.IsRecording,
            isWindowMaximized: IsMaximized);
        Screen.RequestWindowAspectResize += OnRequestWindowAspectResize;
        Screen.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => FullScreenToolbar.Dismiss()), handledEventsToo: true);
        StatusOverlay.Attach(controller);
        DebugOverlay.Attach(controller);
        CommandBar.Attach(controller, this);
        FullScreenToolbar.Attach(controller, this);
        FullScreenToolbar.StateChanged += OnFullScreenToolbarStateChanged;

        InstallWin32Hooks();
        var remembered = controller.RememberedWindowSize;
        ResizeWindowToStageSize(
            remembered is { } size ? new Size(size.Width, size.Height) : new Size(DefaultStageWidth, DefaultStageHeight),
            centerOnScreen: true);

        RootGrid.Loaded += OnRootLoaded;
        RootGrid.ActualThemeChanged += (_, _) => AppTheme.ApplyCaptionButtonColors(AppWindow.TitleBar, RootGrid.ActualTheme);
        RootGrid.PreviewKeyDown += OnRootPreviewKeyDown;
        RootGrid.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnRootPointerMoved), handledEventsToo: true);
        RootGrid.AddHandler(UIElement.PointerExitedEvent, new PointerEventHandler(OnRootPointerExited), handledEventsToo: true);
        HeaderBar.SizeChanged += (_, _) =>
        {
            UpdateCommandBarWidth();
            UpdateTitleBarRegions();
        };
        CommandBar.InteractiveArea.SizeChanged += (_, _) => UpdateTitleBarRegions();

        AppWindow.Changed += OnAppWindowChanged;
        Closed += OnWindowClosed;
        controller.PropertyChanged += OnControllerPropertyChanged;
        KeyShortcuts.Shared.PropertyChanged += OnKeyShortcutsChanged;

        RefreshMonitorProperties();
        UpdatePointerLockPolicy();
        controller.Start();
    }

    public SessionController Controller { get; }

    private DialogQueue Dialogs { get; } = new();

    public static ElementTheme ThemeFor(ScreenPicture picture) =>
        picture.Kind == ScreenPictureKind.None ? ElementTheme.Dark : ElementTheme.Default;

    public static string ObservingSuffix(SessionMode mode) =>
        mode == SessionMode.Observe ? "· " + L.Tr("Observing") : "";

    public void OpenCustomizeToolbar()
    {
        if (_isClosed)
        {
            return;
        }
        _wantsCustomizeToolbar = true;
        DrainWindowPrompts();
    }

    public void ExitFullScreen()
    {
        if (_isClosed || AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen)
        {
            return;
        }
        MarkFullscreenWindow(false);
        AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        ConfigureTitleBar();
        if (_boundsBeforeFullScreen is { } bounds)
        {
            AppWindow.MoveAndResize(bounds);
        }
        UpdateTitleBarInsets();
        UpdateTitleBarRegions();
    }

    private void EnterFullScreen()
    {
        if (_isClosed || AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            return;
        }
        if (AppWindow.Presenter is OverlappedPresenter { State: not OverlappedPresenterState.Restored } overlapped)
        {
            overlapped.Restore();
        }
        _boundsBeforeFullScreen = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).ClearRegionRects(NonClientRegionKind.Passthrough);
        SetTitleBar(null);
        ExtendsContentIntoTitleBar = false;
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        AssertFullScreenOverTaskbar();
        AlignToMonitor();
    }

    private void ConfigureTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        SetTitleBar(HeaderBar);
        AppTheme.ApplyCaptionButtonColors(AppWindow.TitleBar, RootGrid.ActualTheme);
    }

    private void AssertFullScreenOverTaskbar()
    {
        // The shell's full-screen detection skips windows carrying the undocumented NonRudeHWND property,
        // which leaves the taskbar above the window.
        Win32.RemovePropW(_hwnd, "NonRudeHWND");
        MarkFullscreenWindow(true);
    }

    private void AlignToMonitor()
    {
        var target = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).OuterBounds;
        if (AppWindow.Position.X != target.X || AppWindow.Position.Y != target.Y ||
            AppWindow.Size.Width != target.Width || AppWindow.Size.Height != target.Height)
        {
            Win32.SetWindowPos(_hwnd, 0, target.X, target.Y, target.Width, target.Height, SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);
        }
    }

    private void MarkFullscreenWindow(bool fullScreen)
    {
        try
        {
            if (_taskbarList is null)
            {
                var taskbarList = Win32.CreateComObject<ITaskbarList2>(ClsidTaskbarList);
                try
                {
                    taskbarList.HrInit();
                }
                catch (COMException)
                {
                    Win32.FinalRelease(taskbarList);
                    return;
                }
                _taskbarList = taskbarList;
            }
            _taskbarList.MarkFullscreenWindow(_hwnd, fullScreen);
        }
        catch (COMException)
        {
        }
    }

    private void CloseWindow()
    {
        if (!_isClosed)
        {
            UiDispatcher.Post(() =>
            {
                if (!_isClosed)
                {
                    Close();
                }
            });
        }
    }

    private unsafe void InstallWin32Hooks()
    {
        _selfHandle = GCHandle.Alloc(this);
        Win32.SetWindowSubclass(_hwnd, &WindowSubclassProc, SubclassId, (nuint)GCHandle.ToIntPtr(_selfHandle));
        Win32.AddClipboardFormatListener(_hwnd);
        _powerNotification = Win32.RegisterPowerSettingNotification(_hwnd, in GuidConsoleDisplayState, 0);
    }

    private unsafe void UninstallWin32Hooks()
    {
        Win32.UnregisterPowerSettingNotification(_powerNotification);
        Win32.RemoveClipboardFormatListener(_hwnd);
        Win32.RemoveWindowSubclass(_hwnd, &WindowSubclassProc, SubclassId);
        _selfHandle.Free();
    }

    private Size MinimumStageSize =>
        Controller.PictureMatchesWindow ? VirtualDisplayMode.MinimumWindowPoints : new Size(320, 200);

    private void ResizeWindowToStageSize(Size stage, bool centerOnScreen)
    {
        if (_isClosed || stage.Width <= 0 || stage.Height <= 0)
        {
            return;
        }
        var scale = this.DpiScale();
        var titleBar = Controller.IsFullScreen ? 0 : TitleBarHeight;
        var (chromeWidth, chromeHeight) = MeasureWindowChrome();
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var availableWidth = Math.Max(MinimumStageSize.Width, (work.Width - chromeWidth) / scale);
        var availableHeight = Math.Max(MinimumStageSize.Height, ((work.Height - chromeHeight) / scale) - titleBar);
        var fit = Math.Min(1.0, Math.Min(availableWidth / stage.Width, availableHeight / stage.Height));
        var width = Math.Min(work.Width, (int)Math.Round(stage.Width * fit * scale) + chromeWidth);
        var height = Math.Min(work.Height, (int)Math.Round(((stage.Height * fit) + titleBar) * scale) + chromeHeight);

        int x;
        int y;
        if (centerOnScreen)
        {
            x = work.X + ((work.Width - width) / 2);
            y = work.Y + ((work.Height - height) / 2);
        }
        else
        {
            var position = AppWindow.Position;
            x = Math.Clamp(position.X, work.X, Math.Max(work.X, work.X + work.Width - width));
            y = Math.Clamp(position.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - height));
        }
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    private void OnRequestWindowAspectResize(Size stage)
    {
        if (!Controller.IsFullScreen && !IsMaximized())
        {
            ResizeWindowToStageSize(stage, centerOnScreen: false);
        }
    }

    private SizeInt32 MinimumWindowSize()
    {
        var scale = this.DpiScale();
        var (chromeWidth, chromeHeight) = MeasureWindowChrome();
        var stage = MinimumStageSize;
        return new SizeInt32(
            (int)Math.Ceiling(stage.Width * scale) + chromeWidth,
            (int)Math.Ceiling((stage.Height + TitleBarHeight) * scale) + chromeHeight);
    }

    private void EnforceMinimumWindowSize()
    {
        if (_isClosed || Controller.IsFullScreen || IsMaximized())
        {
            return;
        }
        var minimum = MinimumWindowSize();
        var current = AppWindow.Size;
        if (current.Width < minimum.Width || current.Height < minimum.Height)
        {
            AppWindow.Resize(new SizeInt32(Math.Max(current.Width, minimum.Width), Math.Max(current.Height, minimum.Height)));
        }
    }

    private (int Width, int Height) MeasureWindowChrome()
    {
        if (Win32.GetWindowRect(_hwnd, out var window) && Win32.GetClientRect(_hwnd, out var client))
        {
            return (
                Math.Max(0, window.Right - window.Left - client.Right),
                Math.Max(0, window.Bottom - window.Top - client.Bottom));
        }
        return (0, 0);
    }

    private bool IsMaximized() =>
        AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };

    private void UpdateTitleBarInsets()
    {
        double left = 0;
        double right = 0;
        if (!Controller.IsFullScreen && RootGrid.XamlRoot is { } root)
        {
            var scale = root.RasterizationScale;
            left = AppWindow.TitleBar.LeftInset / scale;
            right = AppWindow.TitleBar.RightInset / scale;
            if (RootGrid.FlowDirection == FlowDirection.RightToLeft)
            {
                (left, right) = (right, left);
            }
        }
        LeftInsetColumn.Width = new GridLength(left);
        RightInsetColumn.Width = new GridLength(right);
        UpdateCommandBarWidth();
    }

    private void UpdateCommandBarWidth()
    {
        if (HeaderBar.ActualWidth <= 0)
        {
            return;
        }
        CommandBar.SetAvailableWidth(
            HeaderBar.ActualWidth - LeftInsetColumn.Width.Value - RightInsetColumn.Width.Value - MinimumTitleWidth - CommandBar.Margin.Right);
    }

    private void UpdateTitleBarRegions()
    {
        if (_isClosed || Controller.IsFullScreen || RootGrid.XamlRoot is not { } root)
        {
            return;
        }
        var area = CommandBar.InteractiveArea;
        var bounds = area.TransformToVisual(null).TransformBounds(new Rect(0, 0, area.ActualWidth, area.ActualHeight));
        var scale = root.RasterizationScale;
        var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        source.SetRegionRects(NonClientRegionKind.Passthrough,
        [
            new RectInt32(
                (int)Math.Floor(bounds.X * scale),
                (int)Math.Floor(bounds.Y * scale),
                (int)Math.Ceiling(bounds.Width * scale),
                (int)Math.Ceiling(bounds.Height * scale)),
        ]);
    }

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.XamlRoot.Changed += (_, _) =>
        {
            UpdateTitleBarInsets();
            UpdateTitleBarRegions();
        };
        UpdateTitleBarInsets();
        UpdateTitleBarRegions();
        AppTheme.ApplyCaptionButtonColors(AppWindow.TitleBar, RootGrid.ActualTheme);
        Screen.FocusInput();
        DrainWindowPrompts();
    }

    private void OnKeyShortcutsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KeyShortcuts.IsRecording))
        {
            UpdatePointerLockPolicy();
            UpdateKeyboardCapture();
        }
    }

    private void ApplyWindowActivation(bool active)
    {
        if (_isClosed || _isWindowActive == active)
        {
            return;
        }
        _isWindowActive = active;
        UpdatePointerLockPolicy();
        UpdateKeyboardCapture();
        Screen.HandleWindowActivationChanged(active);
        if (active)
        {
            Controller.WindowActivated();
        }
        else
        {
            Controller.WindowDeactivated();
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (_isClosed)
        {
            return;
        }
        if (args.DidPresenterChange)
        {
            ApplyFullScreen(sender.Presenter.Kind == AppWindowPresenterKind.FullScreen);
        }
        if (IsMaximized())
        {
            UiDispatcher.Post(EnterFullScreen);
        }
        if (args.DidSizeChange || args.DidPresenterChange)
        {
            UpdateTitleBarInsets();
            UpdateTitleBarRegions();
        }
    }

    private void ApplyFullScreen(bool fullScreen)
    {
        Controller.IsFullScreen = fullScreen;
        HeaderBar.Visibility = fullScreen ? Visibility.Collapsed : Visibility.Visible;
        if (fullScreen)
        {
            FullScreenToolbar.Activate();
        }
        else
        {
            FullScreenToolbar.Deactivate();
        }
        EnforceMinimumWindowSize();
        UpdatePointerLockPolicy();
        Screen.HandleFullScreenChanged();
    }

    private void OnFullScreenToolbarStateChanged(object? sender, EventArgs e) =>
        UpdatePointerLockPolicy();

    private void OnRootPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!Controller.IsFullScreen)
        {
            return;
        }
        var point = e.GetCurrentPoint(FullScreenToolbar);
        var properties = point.Properties;
        FullScreenToolbar.HandlePointerMoved(
            point.Position,
            properties.IsLeftButtonPressed || properties.IsRightButtonPressed || properties.IsMiddleButtonPressed,
            Controller.IsPointerLocked);
    }

    private void OnRootPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (Controller.IsFullScreen)
        {
            FullScreenToolbar.HandlePointerExited();
        }
    }

    private void OnControllerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case "":
            case nameof(SessionController.Phase):
            case nameof(SessionController.CurrentCredentialPrompt):
            case nameof(SessionController.CurrentAlert):
                UpdatePointerLockPolicy();
                UpdateKeyboardCapture();
                DrainWindowPrompts();
                break;
            case nameof(SessionController.Picture):
                UpdatePointerLockPolicy();
                UpdateKeyboardCapture();
                break;
            case nameof(SessionController.Mode):
            case nameof(SessionController.Capabilities):
            case nameof(SessionController.IsZoomModeOn):
                UpdatePointerLockPolicy();
                UpdateKeyboardCapture();
                break;
            case nameof(SessionController.IsPointerLocked):
                FullScreenToolbar.IsHitTestVisible = !Controller.IsPointerLocked;
                if (Controller.IsPointerLocked)
                {
                    FullScreenToolbar.HandlePointerExited();
                }
                break;
            case nameof(SessionController.IsPointerLockOn):
                if (Controller.IsPointerLockOn)
                {
                    FullScreenToolbar.Dismiss();
                }
                UpdatePointerLockPolicy();
                break;
            case nameof(SessionController.IsShowingResolution):
                UpdatePointerLockPolicy();
                break;
            case nameof(SessionController.PictureMatchesWindow):
                EnforceMinimumWindowSize();
                break;
        }
    }

    private void UpdatePointerLockPolicy()
    {
        var available = SessionCommand.PointerLock.IsOffered(Controller) && Controller.CanLockPointer;
        var paused = (Controller.IsFullScreen && FullScreenToolbar.PausesPointerLock) ||
                     Controller.IsZoomModeOn ||
                     Controller.IsShowingResolution ||
                     !Controller.IsControlling ||
                     Controller.Picture.Kind == ScreenPictureKind.None ||
                     Dialogs.IsOpen ||
                     Controller.CurrentCredentialPrompt is not null ||
                     Controller.CurrentAlert is not null ||
                     KeyShortcuts.Shared.IsRecording;
        Screen.SetLocksPointer(Controller.IsPointerLockOn && available && !paused);
    }

    private void UpdateKeyboardCapture()
    {
        var captures = _isWindowActive &&
                       !_isMinimized &&
                       !_isClosed &&
                       !Dialogs.IsOpen &&
                       !KeyShortcuts.Shared.IsRecording &&
                       Controller.IsControlling;
        if (captures == _capturesKeyboard)
        {
            return;
        }
        _capturesKeyboard = captures;
        if (captures)
        {
            WinKeyHook.Capture(_keyTarget);
        }
        else
        {
            WinKeyHook.Release(_keyTarget);
        }
    }

    private void DrainWindowPrompts()
    {
        if (_isClosed || Dialogs.IsOpen || RootGrid.XamlRoot is not { } root)
        {
            return;
        }

        if (Controller.CurrentCredentialPrompt is { } prompt && _handledPromptId != prompt.Id)
        {
            _handledPromptId = prompt.Id;
            _ = PresentModalDialogAsync(Dialogs.ShowAsync(new CredentialsDialog(Controller, prompt), root));
            return;
        }

        if (Controller.Phase is SessionPhase.ChoosingSessionPhase choosing && !ReferenceEquals(_handledChoicePrompt, choosing.Prompt))
        {
            _handledChoicePrompt = choosing.Prompt;
            _ = PresentModalDialogAsync(Dialogs.ShowAlertAsync(choosing.Prompt.Alert(Controller, CloseWindow), root));
            return;
        }

        if (Controller.Phase is SessionPhase.FailedPhase failed && !ReferenceEquals(_handledFailure, failed.Failure))
        {
            if (failed.Failure.Kind == SessionFailureKind.AuthenticationFailed && Controller.CurrentCredentialPrompt is not null)
            {
                return;
            }
            _handledFailure = failed.Failure;
            _ = PresentModalDialogAsync(Dialogs.ShowAlertAsync(failed.Failure.SessionAlert(Controller, CloseWindow), root));
            return;
        }

        if (Controller.Phase is SessionPhase.DisconnectedPhase && !Controller.IsClosing && !_handledDisconnected)
        {
            _handledDisconnected = true;
            _ = PresentModalDialogAsync(Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Connection Closed"), "", L.Tr("Close"), CloseWindow), root));
            return;
        }

        if (Controller.CurrentAlert is { } alert)
        {
            Controller.CurrentAlert = null;
            _ = PresentModalDialogAsync(Dialogs.ShowAlertAsync(alert, root));
            return;
        }

        if (_wantsCustomizeToolbar)
        {
            _wantsCustomizeToolbar = false;
            var slots = Controller.IsFullScreen ? FullScreenToolbar.Slots : CommandBar.Slots;
            _ = PresentModalDialogAsync(Dialogs.ShowAsync(new CustomizeToolbarDialog(Controller, slots), root));
        }
    }

    private async Task PresentModalDialogAsync(Task presentation)
    {
        Controller.ReleaseAllKeys();
        UpdatePointerLockPolicy();
        UpdateKeyboardCapture();
        try
        {
            await presentation;
        }
        finally
        {
            if (!_isClosed)
            {
                UpdatePointerLockPolicy();
                UpdateKeyboardCapture();
                if (_isWindowActive)
                {
                    Screen.FocusInput();
                }
                DrainWindowPrompts();
            }
        }
    }

    private void OnKeyEvent(WinKeyEvent keyEvent)
    {
        if (_isClosed)
        {
            return;
        }
        Screen.TrackReleaseChord(keyEvent);
        if (!keyEvent.IsModifier &&
            keyEvent.IsKeyDown &&
            KeyShortcuts.Shared.Action(KeyShortcut.FromVirtualKey(keyEvent.VirtualKey, keyEvent.Modifiers, keyEvent.IsExtended)) is { } action &&
            ExecuteShortcutAction(action))
        {
            return;
        }
        Controller.HandleWinKey(keyEvent);
    }

    private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_capturesKeyboard || KeyShortcuts.Shared.IsRecording || Dialogs.IsOpen)
        {
            return;
        }
        if (KeyShortcuts.Shared.Action(KeyShortcut.FromVirtualKey((int)e.Key, EventModifiers.Current, e.KeyStatus.IsExtendedKey)) is { } action &&
            ExecuteShortcutAction(action))
        {
            e.Handled = true;
        }
    }

    private bool ExecuteShortcutAction(ShortcutAction action)
    {
        static bool Run(bool available, Action perform)
        {
            if (available)
            {
                perform();
            }
            else
            {
                Win32.MessageBeep(Win32.MbOk);
            }
            return true;
        }

        switch (action)
        {
            case ShortcutAction.NewConnection:
                ScreenSharingApp.Current.ShowMainWindow().OpenNewConnection();
                return true;
            case ShortcutAction.Disconnect:
                Controller.Close();
                return true;
            case ShortcutAction.SyncClipboard:
                return Run(
                    SessionCommand.Clipboard.IsEnabled(Controller),
                    () => Controller.SetClipboardSharing(!Controller.ClipboardSharing));
            case ShortcutAction.ReceiveClipboard:
                return Run(Controller.CanReceiveClipboard(), Controller.GetClipboardFromRemote);
            case ShortcutAction.SendClipboard:
                return Run(Controller.CanSendClipboard(), Controller.SendClipboardToRemote);
            case >= ShortcutAction.Display1 and <= ShortcutAction.Display8:
                var index = action - ShortcutAction.Display1;
                return Run(
                    SessionCommand.Displays.IsAvailable(Controller) && index < Controller.Displays.Count,
                    () => Controller.SelectDisplay(new DisplaySelection.SingleDisplay(Controller.Displays[index].Id)));
            case ShortcutAction.AllDisplays:
                return Run(SessionCommand.Displays.IsAvailable(Controller), () => Controller.SelectDisplay(DisplaySelection.All));
            case ShortcutAction.AdaptiveQuality:
            case ShortcutAction.FullQuality:
                return Run(
                    SessionCommand.Quality.IsOffered(Controller),
                    () => Controller.SetQuality(action == ShortcutAction.FullQuality ? SessionQuality.Full : SessionQuality.Adaptive));
            case ShortcutAction.CustomizeToolbar:
                OpenCustomizeToolbar();
                return true;
            default:
                return action.Command() is { } command && Run(command.IsAvailable(Controller), () => command.Perform(Controller));
        }
    }

    private void RefreshMonitorProperties()
    {
        var monitor = Win32.MonitorFromWindow(_hwnd, Win32.MonitorDefaultToNearest);
        _monitor = monitor;
        Controller.DisplaySupportsHdr = DisplayHdr.IsSupported(monitor);
        if (MonitorRefreshRate(monitor) is { } rate)
        {
            Controller.ScreenRefreshRateDidChange(rate);
        }
    }

    private static unsafe int? MonitorRefreshRate(nint monitor)
    {
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        if (monitor == 0 || !Win32.GetMonitorInfoW(monitor, ref info))
        {
            return null;
        }
        var mode = new DevMode { Size = (ushort)sizeof(DevMode) };
        return Win32.EnumDisplaySettingsW(info.DeviceName, EnumCurrentSettings, ref mode) && mode.DisplayFrequency > 1
            ? (int)mode.DisplayFrequency
            : null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowSubclassProc(nint hWnd, uint message, nuint wParam, nint lParam, nuint subclassId, nuint refData)
    {
        if (GCHandle.FromIntPtr((nint)refData).Target is SessionWindow { _isClosed: false } window &&
            window.HandleSubclassMessage(message, wParam, lParam, out var result))
        {
            return result;
        }
        return Win32.DefSubclassProc(hWnd, message, wParam, lParam);
    }

    private unsafe bool HandleSubclassMessage(uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (message)
        {
            case WmInput:
                Screen.HandleRawMouseInput(lParam);
                return false;
            case WmSetCursor:
                if ((lParam & 0xFFFF) == 1 && !Dialogs.IsOpen && Screen.TryApplyWin32Cursor())
                {
                    result = 1;
                    return true;
                }
                return false;
            case WmEnterSizeMove:
                Controller.BeginLiveWindowResize();
                Screen.NotifyLiveResizeStarted();
                return false;
            case WmExitSizeMove:
                Controller.EndLiveWindowResize();
                Screen.NotifyLiveResizeEnded();
                return false;
            case WmSysCommand when (wParam & 0xFFF0) == ScMaximize:
                UiDispatcher.Post(EnterFullScreen);
                return true;
            case Win32.WmGetMinMaxInfo:
                if (lParam != 0 && !Controller.IsFullScreen)
                {
                    var minimum = MinimumWindowSize();
                    var info = (MinMaxInfo*)lParam;
                    info->MinTrackSize.X = Math.Max(info->MinTrackSize.X, minimum.Width);
                    info->MinTrackSize.Y = Math.Max(info->MinTrackSize.Y, minimum.Height);
                }
                return false;
            case WmActivate:
                var active = (wParam & 0xFFFF) != 0;
                ApplyWindowActivation(active);
                if (active && (wParam >> 16) == 0 && Controller.IsFullScreen)
                {
                    AssertFullScreenOverTaskbar();
                }
                return false;
            case WmSize:
                var minimized = wParam == SizeMinimized;
                if (minimized != _isMinimized)
                {
                    _isMinimized = minimized;
                    UpdateKeyboardCapture();
                    Screen.SetOccluded(minimized);
                    Controller.SetScreenVisible(!minimized);
                    if (!minimized && Controller.IsFullScreen)
                    {
                        AssertFullScreenOverTaskbar();
                    }
                }
                return false;
            case WmMove:
                if (Win32.MonitorFromWindow(_hwnd, Win32.MonitorDefaultToNearest) != _monitor)
                {
                    RefreshMonitorProperties();
                }
                UpdateTitleBarRegions();
                Screen.NotifyWindowMovedOrMonitorChanged();
                return false;
            case WmDisplayChange:
            case WmDpiChanged:
                RefreshMonitorProperties();
                UpdateTitleBarRegions();
                Screen.NotifyWindowMovedOrMonitorChanged();
                return false;
            case WmInputLangChange:
                Controller.LocalKeyboardLayoutDidChange();
                return false;
            case WmClipboardUpdate:
                if (_isWindowActive && Controller.ClipboardSharing && Controller.Phase is SessionPhase.ConnectedPhase)
                {
                    Controller.SendChangedClipboard();
                }
                return false;
            case WmPowerBroadcast:
                if (wParam == PbtPowerSettingChange && lParam != 0)
                {
                    var setting = (PowerBroadcastSetting*)lParam;
                    if (setting->PowerSetting == GuidConsoleDisplayState && setting->DataLength >= 1)
                    {
                        Controller.SetLocalScreensAsleep(setting->Data == 0);
                    }
                }
                return false;
            default:
                return false;
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _isWindowActive = false;
        WinKeyHook.Release(_keyTarget);
        FullScreenToolbar.StateChanged -= OnFullScreenToolbarStateChanged;
        AppWindow.Changed -= OnAppWindowChanged;
        Controller.PropertyChanged -= OnControllerPropertyChanged;
        KeyShortcuts.Shared.PropertyChanged -= OnKeyShortcutsChanged;

        Controller.Abort();

        CommandBar.Detach();
        FullScreenToolbar.Detach();
        StatusOverlay.Detach();
        DebugOverlay.Detach();
        Screen.Dispose();
        UninstallWin32Hooks();
    }
}
