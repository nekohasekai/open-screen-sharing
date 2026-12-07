using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public readonly record struct VirtualDisplayMode(int Width, int Height, int Density)
{
    public const double MinimumLongSide = 800;
    public const double MinimumShortSide = 525;
    public static readonly Size MinimumWindowPoints = new(MinimumLongSide * 0.75, MinimumShortSide * 0.75);
    public const double MinimumScale = 1.0;
    public const double MaximumScale = 2.0;
    public const double ScaleStep = 0.25;

    public static IReadOnlyList<double> ResolutionScales { get; } =
        [1.0, 1.25, 1.5, 1.75, 2.0];

    public int PixelWidth => Width * Density;
    public int PixelHeight => Height * Density;

    public static double ClampScale(double scale)
    {
        var stepped = Math.Round(scale / ScaleStep) * ScaleStep;
        return Math.Clamp(stepped, MinimumScale, MaximumScale);
    }

    // ScreenSharing's -[SSSessionView setDynamicSize:] requests two pixels per point (ScreenSharing 776.27,
    // macOS 27.0.1 26A434, UUID EC0B2C20-F816-3FCE-822D-F9403C09EB50, -[SSSessionView setDynamicSize:]
    // 0x1cc0a3788..0x1cc0a37f0).
    public static VirtualDisplayMode? Matching(Size area, double screenScale, double resolutionScale = 1.0)
    {
        if (area.Width < 1 || area.Height < 1)
        {
            return null;
        }
        var density = screenScale > 1.0 ? 2 : 1;
        var pointsW = area.Width * resolutionScale;
        var pointsH = area.Height * resolutionScale;
        var grow = Math.Max(
            1.0,
            Math.Max(
                MinimumLongSide / Math.Max(pointsW, pointsH),
                MinimumShortSide / Math.Min(pointsW, pointsH)));
        return new VirtualDisplayMode(
            Width: (int)Math.Floor((pointsW * grow) + 0.001),
            Height: (int)Math.Floor((pointsH * grow) + 0.001),
            Density: density);
    }

    public static int LargestSide(Size screen, double screenScale) =>
        Matching(screen, screenScale, MaximumScale) is { } mode
            ? Math.Max(mode.PixelWidth, mode.PixelHeight)
            : 0;

    public VirtualDisplayMode AlignedToWidthMultiple(int multiple)
    {
        if (multiple <= 1)
        {
            return this;
        }
        var width = Width;
        while (width > 1 && (width * Density) % multiple != 0)
        {
            width--;
        }
        return this with { Width = width };
    }
}

public sealed class VirtualDisplayRequests
{
    private Action<VirtualDisplayMode>? _send;
    private int _widthMultiple = 1;
    private bool _sizedByConnection;
    private (int Width, int Height)? _framebufferSize;
    private VirtualDisplayMode? _sent;
    private bool _awaitsAnswer;

    public bool IsOpening { get; private set; }
    public Action? OnIdle { get; set; }
    public bool IsIdle => !_awaitsAnswer && !IsOpening;

    public void Reset(int widthMultiple = 1, bool sizedByConnection = false, Action<VirtualDisplayMode>? sender = null)
    {
        _send = sender;
        _widthMultiple = Math.Max(1, widthMultiple);
        _sizedByConnection = sizedByConnection;
        _framebufferSize = null;
        _sent = null;
        _awaitsAnswer = false;
        IsOpening = false;
    }

    public void Open()
    {
        IsOpening = true;
    }

    public void ConnectionDidOpen(bool offersVirtualDisplay)
    {
        if (!IsOpening)
        {
            return;
        }
        IsOpening = false;
        if (_sizedByConnection &&
            _sent is { } sent &&
            _framebufferSize == (sent.PixelWidth, sent.PixelHeight))
        {
            Answered();
        }
        else if (!offersVirtualDisplay)
        {
            _awaitsAnswer = false;
            _sent = null;
            ReportIdle();
        }
        else
        {
            ReportIdle();
        }
    }

    public void Request(VirtualDisplayMode requested)
    {
        var mode = requested.AlignedToWidthMultiple(_widthMultiple);
        if (mode == _sent || _send is null)
        {
            return;
        }
        _sent = mode;
        _awaitsAnswer = true;
        _send(mode);
    }

    public void FramebufferDidChange(int width, int height, bool resized)
    {
        var size = (width, height);
        var previous = _framebufferSize;
        if (resized)
        {
            _framebufferSize = size;
        }
        if (!_awaitsAnswer || _sent is not { } sent)
        {
            return;
        }
        if ((sent.PixelWidth == width && sent.PixelHeight == height) ||
            (resized && previous is not null && previous != size))
        {
            Answered();
        }
    }

    public void DisplaysDidChange(IReadOnlyList<RemoteDisplay> displays, int framebufferWidth, int framebufferHeight)
    {
        if (!_awaitsAnswer ||
            _sent is not { } sent ||
            sent.PixelWidth != framebufferWidth ||
            sent.PixelHeight != framebufferHeight ||
            !displays.Any(d => d.IsVirtual && d.Width == sent.Width && d.Height == sent.Height))
        {
            return;
        }
        Answered();
    }

    private void Answered()
    {
        _awaitsAnswer = false;
        ReportIdle();
    }

    private void ReportIdle()
    {
        if (IsIdle)
        {
            OnIdle?.Invoke();
        }
    }
}
