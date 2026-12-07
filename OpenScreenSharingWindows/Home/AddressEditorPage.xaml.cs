using System.Globalization;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed record AddressEditorContext(AddressesContext Addresses, Guid? EndpointId);

public sealed partial class AddressEditorPage : SheetPage
{
    private AddressesContext _addresses = null!;
    private ComputerEndpoint _endpoint = null!;
    private bool _isNew;
    private bool _customizedNetwork;
    private bool _isInvalid;
    private string _addressText = "";

    public AddressEditorPage()
    {
        InitializeComponent();
        BandwidthSlider.Minimum = NetworkConfiguration.MinBandwidthMbps;
        BandwidthSlider.Maximum = NetworkConfiguration.MaxBandwidthMbps;
        Loaded += (_, _) =>
        {
            if (_isNew)
            {
                AddressBox.Focus(FocusState.Programmatic);
            }
        };
    }

    public string AddressText
    {
        get => _addressText;
        set
        {
            if (!SetProperty(ref _addressText, value))
            {
                return;
            }
            IsInvalid = false;
            IsPrimaryButtonEnabled = !_isNew || TrimmedAddress.Length > 0;
            if (ParsedAddress() is { } address)
            {
                Apply(WithAddress(address));
            }
        }
    }

    public bool UsesHighPerformance => _addresses.UsesHighPerformance;

    public int QualityIndex
    {
        get => _endpoint.NetworkConfiguration.Quality == NetworkQuality.Internet ? 1 : 0;
        set
        {
            var quality = value == 1 ? NetworkQuality.Internet : NetworkQuality.LocalNetwork;
            if (value >= 0 && quality != _endpoint.NetworkConfiguration.Quality)
            {
                Customize(_endpoint.NetworkConfiguration with { Quality = quality });
            }
        }
    }

    public bool ShowsHighDefinition => UsesHighPerformance && _endpoint.NetworkConfiguration.Quality == NetworkQuality.Internet;

    public bool ShowsBandwidth => ShowsHighDefinition && _endpoint.NetworkConfiguration.InternetHighDefinition;

    public bool HighDefinition
    {
        get => _endpoint.NetworkConfiguration.InternetHighDefinition;
        set
        {
            if (value != _endpoint.NetworkConfiguration.InternetHighDefinition)
            {
                Customize(_endpoint.NetworkConfiguration with { InternetHighDefinition = value });
            }
        }
    }

    public double Bandwidth
    {
        get => _endpoint.NetworkConfiguration.BandwidthMbps;
        set
        {
            var mbps = (int)Math.Round(value);
            if (mbps != _endpoint.NetworkConfiguration.BandwidthMbps)
            {
                Customize(_endpoint.NetworkConfiguration with { InternetBandwidthMbps = mbps });
            }
        }
    }

    public string BandwidthText => L.Tr("{0} Mbps", _endpoint.NetworkConfiguration.BandwidthMbps);

    public string MinimumBandwidthText => NetworkConfiguration.MinBandwidthMbps.ToString(CultureInfo.InvariantCulture);

    public string MaximumBandwidthText => NetworkConfiguration.MaxBandwidthMbps.ToString(CultureInfo.InvariantCulture);

    public bool IsInvalid
    {
        get => _isInvalid;
        private set => SetProperty(ref _isInvalid, value);
    }

    public bool CanDelete => !_isNew && _addresses.Endpoints.Count > 1;

    private string TrimmedAddress => _addressText.Trim();

    protected override void Open(object? parameter)
    {
        var context = (AddressEditorContext)parameter!;
        _addresses = context.Addresses;
        var defaultPort = _addresses.RemoteProtocol.DefaultPort();
        var existing = _addresses.Endpoints.FirstOrDefault(endpoint => endpoint.Id == context.EndpointId);
        _isNew = existing is null;
        _endpoint = existing ?? new ComputerEndpoint(
            Guid.NewGuid(),
            new ComputerAddress("", defaultPort),
            NetworkConfiguration.DefaultConfiguration(AddressKind.PrivateNetwork));
        _addressText = _isNew ? "" : _endpoint.Address.Description(defaultPort);
        SheetTitle = _isNew ? L.Tr("New Address") : L.Tr("Edit Address");
        CloseButtonText = _isNew ? L.Tr("Cancel") : "";
        PrimaryButtonText = _isNew ? L.Tr("Add") : L.Tr("Done");
        IsPrimaryButtonEnabled = !_isNew;
        OnPropertyChanged(string.Empty);
    }

    public override void OnPrimaryButtonClick()
    {
        if (ParsedAddress() is not { } address)
        {
            IsInvalid = true;
            AddressBox.Focus(FocusState.Programmatic);
            return;
        }
        _endpoint = WithAddress(address);
        if (!_isNew)
        {
            Commit();
        }
        else if (!_addresses.Endpoints.Any(endpoint => endpoint.Address.Matches(address)))
        {
            _addresses.Endpoints.Add(_endpoint);
        }
        Sheet.GoBack();
    }

    public override void OnCloseButtonClick()
    {
        if (!_isNew)
        {
            Commit();
        }
        Sheet.GoBack();
    }

    private void Commit()
    {
        var index = _addresses.Endpoints.FindIndex(existing => existing.Id == _endpoint.Id);
        if (index >= 0)
        {
            _addresses.Endpoints[index] = _endpoint;
        }
    }

    private ComputerAddress? ParsedAddress() =>
        ConnectionTarget.ParseEndpoint(TrimmedAddress) is { } parsed
            ? new ComputerAddress(parsed.Host, parsed.Port ?? _addresses.RemoteProtocol.DefaultPort())
            : null;

    private ComputerEndpoint WithAddress(ComputerAddress address) =>
        _isNew && !_customizedNetwork
            ? _endpoint with { Address = address, NetworkConfiguration = NetworkConfiguration.DefaultConfiguration(address.Kind) }
            : _endpoint with { Address = address };

    private void Customize(NetworkConfiguration configuration)
    {
        _customizedNetwork = true;
        Apply(_endpoint with { NetworkConfiguration = configuration });
    }

    private void Apply(ComputerEndpoint endpoint)
    {
        _endpoint = endpoint;
        OnPropertyChanged(nameof(QualityIndex));
        OnPropertyChanged(nameof(ShowsHighDefinition));
        OnPropertyChanged(nameof(ShowsBandwidth));
        OnPropertyChanged(nameof(HighDefinition));
        OnPropertyChanged(nameof(Bandwidth));
        OnPropertyChanged(nameof(BandwidthText));
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_addresses.Endpoints.Count > 1)
        {
            _addresses.Endpoints.RemoveAll(endpoint => endpoint.Id == _endpoint.Id);
        }
        Sheet.GoBack();
    }
}
