using System.Collections.ObjectModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class ConnectToPage : SheetPage
{
    private ConnectionSetup _setup = null!;
    private string? _checkedId;
    private string _text = "";
    private SetupProblem? _problem;
    private SetupProblem? _nearbyProblem;
    private NearbyItem? _menuItem;

    public ConnectToPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public ObservableCollection<NearbyItem> Nearby { get; } = [];

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value))
            {
                Problem = null;
                UpdateState();
            }
        }
    }

    public SetupProblem? Problem
    {
        get => _problem;
        private set => SetProperty(ref _problem, value);
    }

    public SetupProblem? NearbyProblem
    {
        get => _nearbyProblem;
        private set => SetProperty(ref _nearbyProblem, value);
    }

    public bool IsConnecting => IsRunning && _checkedId is null;

    public bool HasNearby => Nearby.Count > 0;

    public bool IsSearchFailed => !HasNearby && NearbyBrowser.Shared.Failure is not null;

    public string SearchFailureMessage =>
        NearbyBrowser.Shared.Failure ?? "";

    public bool IsNothingFound => !HasNearby && !IsSearchFailed && NearbyBrowser.Shared.HasSearched;

    public bool IsSearching => !HasNearby && !IsSearchFailed && !NearbyBrowser.Shared.HasSearched;

    private string Typed => _text.Trim();

    protected override void Open(object? parameter)
    {
        _setup = (ConnectionSetup)parameter!;
        Sheet.BrowseNearby();
        SheetTitle = L.Tr("New Connection");
        CloseButtonText = L.Tr("Cancel");
        PrimaryButtonText = L.Tr("Next");
        UpdateState();

        if (_setup.Link is { } link)
        {
            Text = (link.Username is { } username ? $"{username}@" : "") +
                   link.Address.Description(link.RemoteProtocol.DefaultPort());
            Connect(new ConnectionTarget(
                link.Address.Host,
                link.Address.Port,
                link.RemoteProtocol,
                link.Username,
                link.Password));
        }
    }

    public override void OnPrimaryButtonClick()
    {
        if (IsRunning || Typed.Length == 0)
        {
            return;
        }
        if (ConnectionTarget.Parse(Typed) is not { } target)
        {
            Problem = new SetupProblem(L.Tr("“{0}” isn’t a valid address.", Typed));
            return;
        }
        Connect(target);
    }

    protected override void OnRunningChanged()
    {
        if (IsIdle)
        {
            _checkedId = null;
        }
        UpdateState();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        NearbyBrowser.Shared.Changed += OnNearbyChanged;
        ComputerStore.Shared.ComputersChanged += OnSavedComputersChanged;
        SyncNearby();
        if (IsIdle)
        {
            AddressBox.Focus(FocusState.Programmatic);
            AddressBox.SelectionStart = AddressBox.Text.Length;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        NearbyBrowser.Shared.Changed -= OnNearbyChanged;
        ComputerStore.Shared.ComputersChanged -= OnSavedComputersChanged;
    }

    private void OnNearbyChanged(object? sender, EventArgs e) => SyncNearby();

    private void OnSavedComputersChanged(object? sender, IReadOnlyList<Computer> e) => SyncNearby();

    private void SyncNearby()
    {
        var saved = ComputerStore.Shared.Computers;
        var nearby = NearbyBrowser.Shared;
        var found = nearby.Computers
            .Where(found => !saved.Any(computer =>
                computer.RemoteProtocol == found.RemoteProtocol &&
                computer.Endpoints.Any(endpoint =>
                    (found.Address is { } address && endpoint.Address.Matches(address)) ||
                    nearby.Computer(endpoint.Address, computer.RemoteProtocol)?.Id == found.Id)))
            .ToArray();
        ObservableCollectionSync.Sync(
            Nearby,
            found,
            (item, computer) => item.Id == computer.Id,
            computer => new NearbyItem(computer) { IsChecking = computer.Id == _checkedId },
            (item, computer) => item.Update(computer));
        UpdateNearbyContainerStates();
        OnPropertyChanged(nameof(HasNearby));
        OnPropertyChanged(nameof(IsSearchFailed));
        OnPropertyChanged(nameof(SearchFailureMessage));
        OnPropertyChanged(nameof(IsNothingFound));
        OnPropertyChanged(nameof(IsSearching));
    }

    private void UpdateState()
    {
        IsPrimaryButtonEnabled = Typed.Length > 0 && IsIdle;
        foreach (var item in Nearby)
        {
            item.IsChecking = _checkedId is not null && item.Id == _checkedId;
        }
        UpdateNearbyContainerStates();
        OnPropertyChanged(nameof(IsConnecting));
    }

    private void UpdateNearbyContainerStates()
    {
        foreach (var item in Nearby)
        {
            if (NearbyList.ContainerFromItem(item) is ListViewItem container)
            {
                container.IsEnabled = IsIdle && item.Computer.Address is not null;
            }
        }
    }

    private void OnNearbyContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        args.ItemContainer.IsEnabled = IsIdle && args.Item is NearbyItem { Computer.Address: not null };
    }

    private void OnNearbyItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is NearbyItem item)
        {
            Choose(item.Computer, allowsOwnScreen: false);
        }
    }

    private void OnNearbyContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!IsIdle ||
            (args.OriginalSource as DependencyObject).AncestorsAndSelf().OfType<ListViewItem>().FirstOrDefault() is not { } target ||
            NearbyList.ItemFromContainer(target) is not NearbyItem item)
        {
            return;
        }
        _menuItem = item;
        if (args.TryGetPosition(target, out var point))
        {
            NearbyMenu.ShowAt(target, new FlyoutShowOptions { Position = point });
        }
        else
        {
            NearbyMenu.ShowAt(target);
        }
        args.Handled = true;
    }

    private void OnViewDetailsClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item)
        {
            Sheet.Push(typeof(NearbyDetailsPage), item.Computer);
        }
    }

    private void Choose(NearbyComputer computer, bool allowsOwnScreen)
    {
        if (IsRunning || computer.Address is not { } address)
        {
            return;
        }
        NearbyProblem = null;
        _checkedId = computer.Id;
        RunTask(token => CheckAsync(
            computer.Name,
            address.Host,
            address.Port,
            computer.RemoteProtocol,
            allowsOwnScreen,
            connectAnyway: () => Choose(computer, allowsOwnScreen: true),
            cancel: null,
            server => new NewComputerDraft(computer.Name, computer.Model, server),
            problem => NearbyProblem = problem,
            token));
    }

    private void Connect(ConnectionTarget target, bool allowsOwnScreen = false)
    {
        if (IsRunning)
        {
            return;
        }
        Problem = null;
        NearbyProblem = null;
        RunTask(token => CheckAsync(
            target.Host,
            target.Host,
            target.Port,
            target.RemoteProtocol,
            allowsOwnScreen,
            connectAnyway: () => Connect(target, allowsOwnScreen: true),
            cancel: () => AddressBox.Focus(FocusState.Programmatic),
            server =>
            {
                var found = NearbyBrowser.Shared.Computer(server.Address, server.RemoteProtocol);
                return new NewComputerDraft(
                    found?.Name ?? server.Address.BonjourServiceName ?? server.Address.Host,
                    found?.Model,
                    server,
                    target.Username ?? "",
                    target.Password ?? "");
            },
            problem =>
            {
                Problem = problem;
                AddressBox.Focus(FocusState.Programmatic);
            },
            token));
    }

    private async Task<Action?> CheckAsync(
        string name,
        string host,
        int? port,
        RemoteProtocol? remoteProtocol,
        bool allowsOwnScreen,
        Action connectAnyway,
        Action? cancel,
        Func<ProbedServer, NewComputerDraft> makeDraft,
        Action<SetupProblem> showProblem,
        CancellationToken cancellationToken)
    {
        var probe = await ServerProber.ProbeAsync(
            host,
            port,
            remoteProtocol,
            checksOwnScreen: !allowsOwnScreen,
            cancellationToken: cancellationToken);
        switch (probe)
        {
            case ProbeResult<ProbedServer>.Failure { Error.Kind: SessionFailureKind.OwnScreen }:
                return () => _ = Sheet.ShowAlertAsync(new AlertState(
                    L.Tr("Connect Anyway?"),
                    L.Tr("“{0}” is the computer you’re using.", name),
                    [
                        new AlertAction(L.Tr("Connect"), Perform: connectAnyway),
                        new AlertAction(L.Tr("Cancel"), AlertRole.Cancel, IsDefault: true, Perform: cancel),
                    ]));
            case ProbeResult<ProbedServer>.Failure { Error: var failure }:
                return () => showProblem(SetupProblem.From(
                    failure,
                    name,
                    remoteProtocol ?? RemoteProtocol.Vnc,
                    asksForUsername: true));
        }

        var server = ((ProbeResult<ProbedServer>.Success)probe).Value;
        var draft = makeDraft(server);
        if (server.Authentication.OpenCredentials is not { } credentials)
        {
            if (!server.Authentication.Account && !server.Authentication.VncPassword)
            {
                return () => showProblem(SetupProblem.From(
                    new SessionFailure(SessionFailureKind.Unsupported),
                    draft.Name,
                    server.RemoteProtocol,
                    asksForUsername: false));
            }
            return () => Sheet.Push(typeof(SetupSignInPage), new SetupSignInContext(_setup, draft));
        }

        var login = await ServerProber.CheckLoginAsync(server, credentials, cancellationToken: cancellationToken);
        return login switch
        {
            ProbeResult<LoginCheckResult>.Failure { Error: var failure } => () => showProblem(SetupProblem.From(
                failure,
                draft.Name,
                server.RemoteProtocol,
                asksForUsername: false)),
            ProbeResult<LoginCheckResult>.Success { Value: var check } =>
                () => _setup.ShowAddresses(Sheet, draft.SignedIn(credentials, check)),
            _ => null,
        };
    }
}
