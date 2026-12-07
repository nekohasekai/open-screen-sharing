using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class ResolutionPanel : UserControl
{
    private readonly SessionController _controller;
    private bool _dragging;
    private bool _syncing;
    private double? _pendingScale;

    public ResolutionPanel(SessionController controller)
    {
        _controller = controller;
        InitializeComponent();
        ScaleSlider.Minimum = VirtualDisplayMode.MinimumScale;
        ScaleSlider.Maximum = VirtualDisplayMode.MaximumScale;
        ScaleSlider.StepFrequency = VirtualDisplayMode.ScaleStep;
        ScaleSlider.TickFrequency = VirtualDisplayMode.ScaleStep;
        ScaleSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _dragging = true), handledEventsToo: true);
        ScaleSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => Commit()), handledEventsToo: true);
        ScaleSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => Commit()), handledEventsToo: true);
    }

    public static Flyout CreateFlyout(SessionController controller)
    {
        var panel = new ResolutionPanel(controller);
        var flyout = new Flyout { Content = panel };
        flyout.Opening += (_, _) => panel.Sync();
        flyout.Opened += (_, _) => controller.IsShowingResolution = true;
        flyout.Closed += (_, _) => controller.IsShowingResolution = false;
        return flyout;
    }

    private void Sync()
    {
        _dragging = false;
        _pendingScale = null;
        _syncing = true;
        ScaleSlider.Value = _controller.ResolutionScale;
        _syncing = false;
        ValueLabel.Text = SessionCommands.ResolutionScaleTitle(_controller.ResolutionScale);
    }

    private void Commit()
    {
        _dragging = false;
        if (_pendingScale is { } scale)
        {
            _pendingScale = null;
            _controller.SetResolutionScale(scale);
        }
    }

    private void OnValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        var scale = VirtualDisplayMode.ClampScale(e.NewValue);
        ValueLabel.Text = SessionCommands.ResolutionScaleTitle(scale);
        if (_syncing)
        {
            return;
        }
        if (_dragging)
        {
            _pendingScale = scale;
        }
        else
        {
            _controller.SetResolutionScale(scale);
        }
    }
}
