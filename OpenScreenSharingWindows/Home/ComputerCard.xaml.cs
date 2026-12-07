using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class ComputerCard : UserControl
{
    public const double AspectRatio = 16.0 / 10.0;
    private const double ScreenCornerRadius = 18;
    private const double DotSize = 12;

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(ComputerCard), new PropertyMetadata(""));

    public static readonly DependencyProperty DetailProperty =
        DependencyProperty.Register(nameof(Detail), typeof(string), typeof(ComputerCard), new PropertyMetadata(""));

    public static readonly DependencyProperty DeviceProperty =
        DependencyProperty.Register(nameof(Device), typeof(DeviceAppearance), typeof(ComputerCard), new PropertyMetadata(null));

    public static readonly DependencyProperty AvailabilityProperty =
        DependencyProperty.Register(
            nameof(Availability),
            typeof(ComputerAvailability),
            typeof(ComputerCard),
            new PropertyMetadata(ComputerAvailability.Unknown, (card, _) => ((ComputerCard)card).UpdateShape()));

    public static readonly DependencyProperty ThumbnailProperty =
        DependencyProperty.Register(nameof(Thumbnail), typeof(ComputerThumbnail), typeof(ComputerCard), new PropertyMetadata(null));

    public ComputerCard()
    {
        InitializeComponent();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Detail
    {
        get => (string)GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public DeviceAppearance? Device
    {
        get => (DeviceAppearance?)GetValue(DeviceProperty);
        set => SetValue(DeviceProperty, value);
    }

    public ComputerAvailability Availability
    {
        get => (ComputerAvailability)GetValue(AvailabilityProperty);
        set => SetValue(AvailabilityProperty, value);
    }

    public ComputerThumbnail? Thumbnail
    {
        get => (ComputerThumbnail?)GetValue(ThumbnailProperty);
        set => SetValue(ThumbnailProperty, value);
    }

    public static ImageSource? ThumbnailImage(ComputerThumbnail? thumbnail, ComputerAvailability availability) =>
        availability == ComputerAvailability.Unavailable ? thumbnail?.Grayscale : thumbnail?.Image;

    public static Stretch ThumbnailStretch(ComputerThumbnail? thumbnail) => thumbnail?.Stretch ?? Stretch.UniformToFill;

    public static Visibility SymbolVisibility(ComputerThumbnail? thumbnail) =>
        thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

    private void OnScreenSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var height = Math.Round(e.NewSize.Width / AspectRatio);
        if (Math.Abs(Screen.Height - height) > 0.5 || double.IsNaN(Screen.Height))
        {
            Screen.Height = height;
            return;
        }
        UpdateShape();
    }

    private void UpdateShape()
    {
        var width = Screen.ActualWidth;
        var height = Screen.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var notched = Availability != ComputerAvailability.Unknown;
        ScreenFill.Data = ScreenShape(width, height, notched);
        ThumbnailShape.Data = ScreenShape(width, height, notched);

        var symbolSize = Math.Min(width * 0.7 / 1.61, height * 0.7 / 1.37);
        NeutralSymbol.FontSize = symbolSize;
        TintedSymbol.FontSize = symbolSize;
    }

    private static PathGeometry ScreenShape(double width, double height, bool notched)
    {
        var radius = Math.Min(ScreenCornerRadius, Math.Min(width, height) / 2);
        var figure = new PathFigure
        {
            StartPoint = new Point(radius, 0),
            IsClosed = true,
            IsFilled = true,
        };
        figure.Segments.Add(new LineSegment { Point = new Point(width - radius, 0) });
        figure.Segments.Add(CornerArc(new Point(width, radius), radius));
        figure.Segments.Add(new LineSegment { Point = new Point(width, height - radius) });
        if (notched)
        {
            var ringRadius = (DotSize / 2) + (DotSize / 4);
            var centerX = width - radius;
            var centerY = height - radius;
            var halfAngle = 2 * Math.Asin(ringRadius / (2 * radius));
            Point OnCorner(double angle) => new(centerX + (radius * Math.Cos(angle)), centerY + (radius * Math.Sin(angle)));
            figure.Segments.Add(CornerArc(OnCorner((Math.PI / 4) - halfAngle), radius));
            figure.Segments.Add(new ArcSegment
            {
                Point = OnCorner((Math.PI / 4) + halfAngle),
                Size = new Size(ringRadius, ringRadius),
                SweepDirection = SweepDirection.Counterclockwise,
            });
        }
        figure.Segments.Add(CornerArc(new Point(width - radius, height), radius));
        figure.Segments.Add(new LineSegment { Point = new Point(radius, height) });
        figure.Segments.Add(CornerArc(new Point(0, height - radius), radius));
        figure.Segments.Add(new LineSegment { Point = new Point(0, radius) });
        figure.Segments.Add(CornerArc(new Point(radius, 0), radius));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static ArcSegment CornerArc(Point to, double radius) =>
        new()
        {
            Point = to,
            Size = new Size(radius, radius),
            SweepDirection = SweepDirection.Clockwise,
        };
}
