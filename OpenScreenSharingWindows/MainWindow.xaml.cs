using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Home;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Io.Nekohasekai.ScreenSharing.SessionUI;
using Io.Nekohasekai.ScreenSharing.Settings;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Io.Nekohasekai.ScreenSharing;

public sealed partial class MainWindow : Window, INotifyPropertyChanged
{
    private const double DefaultWidthDips = 900;
    private const double DefaultHeightDips = 560;
    private const double MinWidthDips = 680;
    private const double MinHeightDips = 440;
    private const string PlacementPreferenceKey = "mainWindowPlacement";

    private SettingsView? _settingsView;
    private DependencyObject? _headerSource;
    private long _headerTitleToken;
    private long _headerActionsToken;
    private readonly List<Action> _pendingUntilLoaded = [];
    private readonly WindowPlacementTracker _placement;
    private readonly NotificationQueue _notifications;
    private bool _isLoaded;
    private bool _isClosed;
    private bool _isWatchingConnections;
    private CancellationTokenSource? _linkLookup;
    private ContentDialog? _linkLookupDialog;

    public MainWindow()
    {
        InitializeComponent();

        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        var title = L.TrDefault("CFBundleDisplayName", "Screen Sharing");
        Title = title;
        AppTitleBar.Title = title;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        this.SetMinimumSize(MinWidthDips, MinHeightDips);
        _placement = new WindowPlacementTracker(
            this, PlacementPreferenceKey, DefaultWidthDips, DefaultHeightDips, MinWidthDips, MinHeightDips);
        _placement.Restore();
        UpdateCaptionButtonColors();

        ComputersPage.Dialogs = Dialogs;

        _notifications = new NotificationQueue(Dialogs, RootGrid);
        AppWindow.Changed += OnAppWindowChanged;
        VisibilityChanged += OnVisibilityChanged;
        Activated += OnActivated;
        Closed += OnWindowClosed;

        MainNavigation.SelectedItem = ConnectionsNavItem;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DialogQueue Dialogs { get; } = new();

    public bool IsConnectionsSelected => !IsSettingsSelected;

    public bool IsSettingsSelected => ReferenceEquals(MainNavigation.SelectedItem, SettingsNavItem);

    public bool CanGoBack => IsSettingsSelected && _settingsView is { CanGoBack: true };

    public void SelectSettingsTab() => MainNavigation.SelectedItem = SettingsNavItem;

    public void OpenNewConnection() => RunWhenLoaded(() => ShowConnectionSetup(null));

    public void OpenRemoteLink(RemoteLink link) => RunWhenLoaded(() => OpenLink(link));

    private void UpdateCaptionButtonColors() => AppTheme.ApplyCaptionButtonColors(AppWindow.TitleBar, RootGrid.ActualTheme);

    private void OnRootThemeChanged(FrameworkElement sender, object args) => UpdateCaptionButtonColors();

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        _placement.OnLoaded();
        UpdateCaptionButtonColors();
        UpdateHeader();
        var pending = _pendingUntilLoaded.ToArray();
        _pendingUntilLoaded.Clear();
        foreach (var action in pending)
        {
            action();
        }
        _notifications.Start();
    }

    internal void RunWhenLoaded(Action action)
    {
        if (_isClosed)
        {
            return;
        }
        if (_isLoaded && RootGrid.XamlRoot is not null)
        {
            action();
            return;
        }
        _pendingUntilLoaded.Add(action);
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        CancelLinkLookup();
        if (IsSettingsSelected)
        {
            if (_settingsView is null)
            {
                _settingsView = new SettingsView(Dialogs);
                _settingsView.Navigated += (_, _) => UpdateHeader();
                SettingsHost.Content = _settingsView;
            }
        }
        else
        {
            _settingsView?.GoBackTo(0);
        }
        OnPropertyChanged(nameof(IsConnectionsSelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
        UpdateHeader();
        UpdateWatchingConnections();
    }

    private void UpdateHeader()
    {
        DependencyObject source = IsSettingsSelected && _settingsView?.CurrentPage is { } settingsPage ? settingsPage : ComputersPage;
        if (!ReferenceEquals(_headerSource, source))
        {
            if (_headerSource is { } previous)
            {
                previous.UnregisterPropertyChangedCallback(PageHeader.TitleProperty, _headerTitleToken);
                previous.UnregisterPropertyChangedCallback(PageHeader.ActionsProperty, _headerActionsToken);
            }
            _headerSource = source;
            _headerTitleToken = source.RegisterPropertyChangedCallback(PageHeader.TitleProperty, (_, _) => UpdateHeader());
            _headerActionsToken = source.RegisterPropertyChangedCallback(PageHeader.ActionsProperty, (_, _) => UpdateHeader());
        }
        var title = PageHeader.GetTitle(source) ?? "";
        PageTitleText.Text = title;
        SettingsBreadcrumbs.ItemsSource = CanGoBack ? _settingsView!.ParentTitles.Append(title).ToArray() : null;
        var actions = PageHeader.GetActions(source);
        if (!ReferenceEquals(ActionsHost.Content, actions))
        {
            ActionsHost.Content = actions;
        }
        OnPropertyChanged(nameof(CanGoBack));
    }

    private void OnSettingsBreadcrumbClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args) =>
        _settingsView!.GoBackTo(args.Index);

    private void OnTitleBarBackRequested(TitleBar sender, object args)
    {
        if (CanGoBack)
        {
            _settingsView!.GoBack();
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args) => UpdateWatchingConnections();

    private void OnVisibilityChanged(object sender, WindowVisibilityChangedEventArgs args) => UpdateWatchingConnections();

    private void OnActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args) => UpdateWatchingConnections();

    private void UpdateWatchingConnections()
    {
        var watching = !_isClosed &&
                       IsConnectionsSelected &&
                       AppWindow.IsVisible &&
                       AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        if (_isWatchingConnections == watching)
        {
            return;
        }
        _isWatchingConnections = watching;
        if (watching)
        {
            AvailabilityMonitor.Shared.Start();
        }
        else
        {
            AvailabilityMonitor.Shared.Stop();
        }
    }

    private void OnNewConnectionRequested(object? sender, EventArgs e) => ShowConnectionSetup(null);

    private void OnEditRequested(object? sender, Computer computer) =>
        _ = Dialogs.ShowAsync(new SheetDialog(typeof(ComputerEditorPage), new ComputerEditorContext(computer)), RootGrid.XamlRoot);

    private void ShowConnectionSetup(RemoteLink? link)
    {
        CancelLinkLookup();
        MainNavigation.SelectedItem = ConnectionsNavItem;
        _ = ShowConnectionSetupAsync(link);
    }

    private async Task ShowConnectionSetupAsync(RemoteLink? link)
    {
        var setup = new ConnectionSetup(link);
        await Dialogs.ShowAsync(new SheetDialog(typeof(ConnectToPage), setup), RootGrid.XamlRoot);
        if (setup.Launch is { } launch)
        {
            SessionWindowManager.OpenSession(launch);
        }
    }

    private void OpenLink(RemoteLink link)
    {
        CancelLinkLookup();
        if (link.Address.BonjourServiceName is not { } serviceName)
        {
            OpenResolvedLink(link, link.Address);
            return;
        }

        var nearby = NearbyBrowser.Shared.Computers
            .FirstOrDefault(computer => computer.RemoteProtocol == RemoteProtocol.Vnc && computer.Name == serviceName);
        if (nearby?.Address is { } nearbyAddress)
        {
            OpenResolvedLink(link, nearbyAddress);
            return;
        }

        _ = ResolveRemoteLinkAsync(link, serviceName);
    }

    private async Task ResolveRemoteLinkAsync(RemoteLink link, string serviceName)
    {
        var lookup = new CancellationTokenSource();
        var finished = false;
        var progressRing = new ProgressRing
        {
            Width = 20,
            Height = 20,
            VerticalAlignment = VerticalAlignment.Center,
            IsActive = true,
        };
        var dialog = new ContentDialog
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                Padding = new Thickness(0, 8, 0, 0),
                Children =
                {
                    progressRing,
                    new TextBlock
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        TextWrapping = TextWrapping.Wrap,
                        Style = AppTheme.Style("BodyTextBlockStyle"),
                        Text = L.Tr("Looking for “{0}”…", serviceName),
                    },
                },
            },
            CloseButtonText = L.Tr("Cancel"),
            DefaultButton = ContentDialogButton.None,
        };
        dialog.Opened += (sender, _) =>
        {
            if (finished || lookup.IsCancellationRequested)
            {
                DialogQueue.Close(sender);
            }
        };
        dialog.Closing += (sender, _) =>
        {
            if (!finished && !DialogQueue.IsSuspended(sender))
            {
                lookup.Cancel();
            }
        };

        _linkLookup = lookup;
        _linkLookupDialog = dialog;
        var showTask = Dialogs.ShowAsync(dialog, RootGrid.XamlRoot);

        var isCurrent = false;
        ComputerAddress? address = null;
        Exception? failure = null;
        try
        {
            address = await NearbyBrowser.Shared.ResolveAsync(serviceName, lookup.Token);
        }
        catch (OperationCanceledException) when (lookup.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            failure = error;
        }
        finally
        {
            finished = true;
            progressRing.IsActive = false;
            isCurrent = ReferenceEquals(_linkLookup, lookup);
            if (isCurrent)
            {
                _linkLookup = null;
                _linkLookupDialog = null;
            }
            DialogQueue.Close(dialog);
            await showTask;
            lookup.Dispose();
        }

        if (!isCurrent || _isClosed)
        {
            return;
        }
        if (failure is not null)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Couldn’t Open Link"), failure), RootGrid.XamlRoot);
        }
        else if (address is not null)
        {
            OpenResolvedLink(link, address);
        }
    }

    private void OpenResolvedLink(RemoteLink link, ComputerAddress address)
    {
        var saved = ComputerStore.Shared.Computer(address, link.RemoteProtocol, link.Username);
        if (saved is null)
        {
            ShowConnectionSetup(link with { Address = address });
            return;
        }

        SessionCredentials? credentials = null;
        if (link.Password is { } password)
        {
            var username = link.Username ?? saved.Username;
            credentials = string.IsNullOrEmpty(username)
                ? SessionCredentials.VncPassword(password)
                : SessionCredentials.Account(username, password);
        }
        SessionWindowManager.OpenSession(new SessionLaunchRequest(saved, link.Username, credentials));
    }

    private void CancelLinkLookup()
    {
        if (_linkLookup is not { } lookup)
        {
            return;
        }
        _linkLookup = null;
        var dialog = _linkLookupDialog!;
        _linkLookupDialog = null;
        lookup.Cancel();
        DialogQueue.Close(dialog);
    }

    private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (KeyShortcuts.Shared.IsRecording || Dialogs.IsOpen)
        {
            return;
        }
        if (IsTextInputFocused(e.OriginalSource as DependencyObject) ||
            IsTextInputFocused(RootGrid.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null))
        {
            return;
        }

        if (KeyShortcuts.Shared.Action(KeyShortcut.FromVirtualKey((int)e.Key, EventModifiers.Current, e.KeyStatus.IsExtendedKey)) is not { } action)
        {
            return;
        }
        switch (action)
        {
            case ShortcutAction.NewConnection:
                ShowConnectionSetup(null);
                break;
            case ShortcutAction.ViewAsIcons:
                AppSettings.Shared.ComputerLayout = ComputerLayout.Grid;
                break;
            case ShortcutAction.ViewAsList:
                AppSettings.Shared.ComputerLayout = ComputerLayout.List;
                break;
            case ShortcutAction.DebugPanel:
                AppSettings.Shared.ShowsDebugInfo = !AppSettings.Shared.ShowsDebugInfo;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private static bool IsTextInputFocused(DependencyObject? source) =>
        source.AncestorsAndSelf().Any(current => current is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox);

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _placement.Close();
        _isClosed = true;
        _pendingUntilLoaded.Clear();
        CancelLinkLookup();
        UpdateWatchingConnections();
        _notifications.Close();
        AppWindow.Changed -= OnAppWindowChanged;
        _settingsView?.Dispose();
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
