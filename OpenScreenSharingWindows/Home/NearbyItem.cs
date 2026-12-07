using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class NearbyItem(NearbyComputer computer) : ObservableObject
{
    private NearbyComputer _computer = computer;
    private bool _isChecking;

    public string Id => _computer.Id;

    public NearbyComputer Computer => _computer;

    public string Name => _computer.Name;

    public string Detail => _computer.Address?.Description(_computer.RemoteProtocol.DefaultPort()) ?? "";

    public DeviceAppearance Device => new(_computer.Model ?? "");

    public bool IsChecking
    {
        get => _isChecking;
        set => SetProperty(ref _isChecking, value);
    }

    public void Update(NearbyComputer computer)
    {
        if (computer == _computer)
        {
            return;
        }
        _computer = computer;
        OnPropertyChanged(string.Empty);
    }
}
