using System.Collections.ObjectModel;
using System.Diagnostics;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed record AddressesContext(
    List<ComputerEndpoint> Endpoints,
    string ComputerName,
    RemoteProtocol RemoteProtocol,
    bool UsesHighPerformance,
    string TrustedFingerprint,
    SessionCredentials? Credentials,
    Action? Next = null);

public sealed partial class AddressesPage : SheetPage
{
    private AddressesContext _context = null!;
    private ComputerEndpoint[] _original = [];
    private IReadOnlyList<ComputerAddress> _suggested = [];
    private EndpointItem? _menuItem;

    public AddressesPage()
    {
        InitializeComponent();
    }

    public ObservableCollection<EndpointItem> Endpoints { get; } = [];

    public ObservableCollection<EndpointItem> Suggestions { get; } = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    public bool IsNothingFound => IsIdle && Suggestions.Count == 0;

    protected override void Open(object? parameter)
    {
        _context = (AddressesContext)parameter!;
        _original = [.. _context.Endpoints];
        Sheet.BrowseNearby();
        _suggested = [];
        Endpoints.Clear();
        Suggestions.Clear();
        SheetTitle = L.Tr("Addresses & Networks");
        ShowsBackButton = _context.Next is not null;
        PrimaryButtonText = _context.Next is not null ? L.Tr("Next") : L.Tr("Done");
        CloseButtonText = L.Tr("Cancel");
        Refresh();
        DiscoverSuggestions();
    }

    protected override void Reopen() => Refresh();

    protected override void OnRunningChanged() => OnPropertyChanged(nameof(IsNothingFound));

    public override void OnPrimaryButtonClick()
    {
        if (_context.Next is { } next)
        {
            next();
        }
        else
        {
            Sheet.GoBack();
        }
    }

    public override void OnCloseButtonClick()
    {
        if (_context.Next is null)
        {
            _context.Endpoints.Clear();
            _context.Endpoints.AddRange(_original);
        }
        base.OnCloseButtonClick();
    }

    private void Refresh()
    {
        var context = _context;
        ObservableCollectionSync.Sync(
            Endpoints,
            context.Endpoints,
            (item, endpoint) => item.Endpoint == endpoint,
            endpoint => new EndpointItem(endpoint, context.RemoteProtocol, context.UsesHighPerformance),
            (_, _) => { });
        var available = _suggested
            .Where(candidate => !context.Endpoints.Any(endpoint => endpoint.Address.Matches(candidate)))
            .Select(candidate => new ComputerEndpoint(Guid.NewGuid(), candidate, NetworkConfiguration.DefaultConfiguration(candidate.Kind)))
            .ToArray();
        ObservableCollectionSync.Sync(
            Suggestions,
            available,
            (item, endpoint) => item.Endpoint.Address == endpoint.Address,
            endpoint => new EndpointItem(endpoint, context.RemoteProtocol, context.UsesHighPerformance),
            (_, _) => { });
        IsPrimaryButtonEnabled = context.Next is null || context.Endpoints.Count > 0;
        OnPropertyChanged(nameof(HasSuggestions));
        OnPropertyChanged(nameof(IsNothingFound));
    }

    private void OnAddClick(object sender, RoutedEventArgs e) =>
        Sheet.Push(typeof(AddressEditorPage), new AddressEditorContext(_context, null));

    private void OnEndpointClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EndpointItem item)
        {
            Sheet.Push(typeof(AddressEditorPage), new AddressEditorContext(_context, item.Endpoint.Id));
        }
    }

    private void OnEndpointsContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (_context.Endpoints.Count <= 1 ||
            (args.OriginalSource as DependencyObject).AncestorsAndSelf().OfType<ListViewItem>().FirstOrDefault() is not { } target ||
            EndpointsList.ItemFromContainer(target) is not EndpointItem item)
        {
            return;
        }
        _menuItem = item;
        if (args.TryGetPosition(target, out var point))
        {
            EndpointMenu.ShowAt(target, new FlyoutShowOptions { Position = point });
        }
        else
        {
            EndpointMenu.ShowAt(target);
        }
        args.Handled = true;
    }

    private void OnDeleteEndpointClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item && _context.Endpoints.Count > 1)
        {
            _context.Endpoints.RemoveAll(endpoint => endpoint.Id == item.Endpoint.Id);
            Refresh();
        }
    }

    private void OnEndpointsDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        _context.Endpoints.Clear();
        _context.Endpoints.AddRange(Endpoints.Select(item => item.Endpoint));
    }

    private void OnSuggestionClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is EndpointItem item &&
            !_context.Endpoints.Any(endpoint => endpoint.Address.Matches(item.Endpoint.Address)))
        {
            _context.Endpoints.Add(item.Endpoint);
            Refresh();
        }
    }

    private void DiscoverSuggestions()
    {
        var context = _context;
        var snapshot = context.Endpoints.ToArray();
        var sshHost = (snapshot.FirstOrDefault(endpoint => endpoint.Address.Kind == AddressKind.PrivateNetwork)
                       ?? snapshot.FirstOrDefault(endpoint => endpoint.Address.Kind != AddressKind.Tailscale))?.Address.Host;
        RunTask(async token =>
        {
            var results = await Task.WhenAll(
                DiscoverSourceAsync(
                    () => ServerProber.SuggestTailscaleAddressesAsync(
                        context.ComputerName,
                        snapshot,
                        context.RemoteProtocol,
                        context.TrustedFingerprint,
                        sshHost,
                        context.Credentials,
                        token),
                    token),
                DiscoverSourceAsync(() => DiscoverNearbyAddressesAsync(context, snapshot, token), token));
            var unique = new List<ComputerAddress>();
            foreach (var address in results.SelectMany(group => group))
            {
                if (!unique.Any(existing => existing.Matches(address)))
                {
                    unique.Add(address);
                }
            }
            return () =>
            {
                _suggested = unique;
                Refresh();
            };
        });
    }

    private static async Task<IReadOnlyList<ComputerAddress>> DiscoverSourceAsync(
        Func<Task<IReadOnlyList<ComputerAddress>>> discover,
        CancellationToken cancellationToken)
    {
        try
        {
            return await discover();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return [];
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"[addresses] discover suggestions failed: {error}");
            return [];
        }
    }

    private static async Task<IReadOnlyList<ComputerAddress>> DiscoverNearbyAddressesAsync(
        AddressesContext context,
        IReadOnlyList<ComputerEndpoint> existing,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(context.TrustedFingerprint))
        {
            return [];
        }
        var candidates = NearbyBrowser.Shared.Computers
            .Where(computer => computer.RemoteProtocol == context.RemoteProtocol)
            .Select(computer => computer.Address)
            .OfType<ComputerAddress>()
            .Where(candidate => !existing.Any(endpoint => endpoint.Address.Matches(candidate)))
            .ToArray();
        var matched = await Task.WhenAll(candidates.Select(async candidate =>
        {
            try
            {
                var result = await ServerProber.ProbeAsync(
                    candidate.Host,
                    candidate.Port,
                    context.RemoteProtocol,
                    cancellationToken: cancellationToken);
                return result is ProbeResult<ProbedServer>.Success { Value: var probed } &&
                       string.Equals(probed.Fingerprint, context.TrustedFingerprint, StringComparison.OrdinalIgnoreCase)
                    ? probed.Address
                    : null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception error)
            {
                Trace.TraceWarning($"[addresses] probe nearby {candidate.Host}:{candidate.Port} failed: {error}");
                return null;
            }
        }));
        return matched.OfType<ComputerAddress>().ToArray();
    }
}
