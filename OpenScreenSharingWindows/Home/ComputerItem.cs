using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml.Media;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class ComputerItem : ObservableObject
{
    private Computer _computer;
    private ComputerAvailability _availability;
    private ComputerThumbnail? _thumbnail;
    private int _thumbnailVersion;
    private bool _isFirst;

    public ComputerItem(Computer computer)
    {
        _computer = computer;
        _availability = AvailabilityMonitor.Shared.AvailabilityOf(computer);
        LoadThumbnail();
    }

    public Guid Id => _computer.Id;

    public Computer Computer => _computer;

    public string Name => _computer.DisplayName;

    public string Detail =>
        _computer.LastConnected is { } lastConnected
            ? L.Tr("Last connected {0}", Formatting.RelativeDate(lastConnected))
            : _computer.AddressDescription;

    public DeviceAppearance Device => _computer.Device;

    public ComputerAvailability Availability => _availability;

    public ComputerThumbnail? Thumbnail => _thumbnail;

    public bool IsFirst
    {
        get => _isFirst;
        set => SetProperty(ref _isFirst, value);
    }

    public void Update(Computer computer)
    {
        var thumbnailChanged = !_computer.Thumbnail.AsSpan().SequenceEqual(computer.Thumbnail);
        _computer = computer;
        _availability = AvailabilityMonitor.Shared.AvailabilityOf(computer);
        if (thumbnailChanged)
        {
            LoadThumbnail();
        }
        OnPropertyChanged(string.Empty);
    }

    public void RefreshAvailability() =>
        SetProperty(ref _availability, AvailabilityMonitor.Shared.AvailabilityOf(_computer), nameof(Availability));

    private void LoadThumbnail()
    {
        _thumbnail = null;
        var version = ++_thumbnailVersion;
        if (_computer.Thumbnail is { Length: > 0 } data)
        {
            _ = DecodeThumbnailAsync(data, version);
        }
    }

    private async Task DecodeThumbnailAsync(byte[] data, int version)
    {
        var image = await Task.Run(() => PixelBitmap.Decode(data));
        if (image is null || version != _thumbnailVersion)
        {
            return;
        }

        var pixels = image.Pixels;
        var gray = new byte[pixels.Length];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var luma = (byte)(((77 * pixels[i + 2]) + (150 * pixels[i + 1]) + (29 * pixels[i])) >> 8);
            gray[i] = luma;
            gray[i + 1] = luma;
            gray[i + 2] = luma;
            gray[i + 3] = pixels[i + 3];
        }

        _thumbnail = new ComputerThumbnail(
            image.ToWriteableBitmap(),
            new PixelBitmap(image.Width, image.Height, gray).ToWriteableBitmap(),
            image.Height > image.Width ? Stretch.Uniform : Stretch.UniformToFill);
        OnPropertyChanged(nameof(Thumbnail));
    }
}
