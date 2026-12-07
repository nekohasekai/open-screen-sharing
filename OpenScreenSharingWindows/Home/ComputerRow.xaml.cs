using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class ComputerRow : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(ComputerRow), new PropertyMetadata(""));

    public static readonly DependencyProperty DetailProperty =
        DependencyProperty.Register(nameof(Detail), typeof(string), typeof(ComputerRow), new PropertyMetadata(""));

    public static readonly DependencyProperty DeviceProperty =
        DependencyProperty.Register(nameof(Device), typeof(DeviceAppearance), typeof(ComputerRow), new PropertyMetadata(null));

    public static readonly DependencyProperty AvailabilityProperty =
        DependencyProperty.Register(nameof(Availability), typeof(ComputerAvailability), typeof(ComputerRow), new PropertyMetadata(ComputerAvailability.Unknown));

    public static readonly DependencyProperty IsFirstProperty =
        DependencyProperty.Register(nameof(IsFirst), typeof(bool), typeof(ComputerRow), new PropertyMetadata(false));

    public ComputerRow()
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

    public bool IsFirst
    {
        get => (bool)GetValue(IsFirstProperty);
        set => SetValue(IsFirstProperty, value);
    }
}
