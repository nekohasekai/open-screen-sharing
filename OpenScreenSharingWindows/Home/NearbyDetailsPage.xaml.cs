using System.Globalization;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Discovery;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class NearbyDetailsPage : SheetPage
{
    private NearbyComputer _computer = null!;

    public NearbyDetailsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => NearbyBrowser.Shared.Changed += OnNearbyChanged;
        Unloaded += (_, _) => NearbyBrowser.Shared.Changed -= OnNearbyChanged;
    }

    public string HostName => _computer.HostName ?? "";

    public bool IsLookingUp => _computer.HostName is null;

    public string Port => _computer.Port?.ToString(CultureInfo.InvariantCulture) ?? "";

    protected override void Open(object? parameter)
    {
        CloseButtonText = L.Tr("Close");
        Show((NearbyComputer)parameter!);
    }

    private void OnNearbyChanged(object? sender, EventArgs e)
    {
        if (NearbyBrowser.Shared.Computers.FirstOrDefault(computer => computer.Id == _computer.Id) is { } refreshed)
        {
            Show(refreshed);
        }
    }

    private void Show(NearbyComputer computer)
    {
        _computer = computer;
        SheetTitle = computer.Name;
        OnPropertyChanged(nameof(HostName));
        OnPropertyChanged(nameof(IsLookingUp));
        OnPropertyChanged(nameof(Port));
    }
}
