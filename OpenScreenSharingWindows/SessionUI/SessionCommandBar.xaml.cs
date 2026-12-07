using System.Collections.ObjectModel;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class SessionCommandItemTemplateSelector : DataTemplateSelector
{
    public DataTemplate? ToggleTemplate { get; set; }
    public DataTemplate? ActionTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) =>
        item is SessionCommandItem { ShowsSelection: true } ? ToggleTemplate : ActionTemplate;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) =>
        SelectTemplateCore(item);
}

public sealed partial class SessionCommandToggleButton : ToggleButton
{
    public SessionCommandToggleButton()
    {
        DefaultStyleKey = typeof(ToggleButton);
    }

    protected override void OnToggle()
    {
    }
}

public sealed partial class SessionCommandBar : UserControl
{
    private const double ItemSpacing = 2;

    private readonly HashSet<FlyoutBase> _openFlyouts = [];
    private SessionController? _controller;
    private ToolbarLayout? _layout;
    private bool _isCompact;

    public SessionCommandBar()
    {
        InitializeComponent();
    }

    public event EventHandler? FlyoutStateChanged;

    public ObservableCollection<SessionCommandItem> Items { get; } = [];

    public FrameworkElement InteractiveArea => Strip;

    public int MaximumSlots { get; set; } = int.MaxValue;

    public int Slots { get; private set; }

    public bool IsFlyoutOpen => _openFlyouts.Count > 0;

    public bool IsCompact
    {
        get => _isCompact;
        set
        {
            _isCompact = value;
            MoreButton.Width = value ? 28 : 40;
            MoreButton.Height = value ? 28 : 32;
            MoreIcon.FontSize = value ? 14 : 16;
        }
    }

    public void Attach(SessionController controller, ISessionToolbarActions actions)
    {
        _controller = controller;
        var more = SessionCommandMenus.CreateMoreMenu(controller, actions);
        TrackFlyout(more);
        MoreButton.Flyout = more;
        controller.PropertyChanged += OnControllerChanged;
        AppSettings.Shared.PropertyChanged += OnSettingsChanged;
        Rebuild();
    }

    public void Detach()
    {
        if (_controller is { } controller)
        {
            controller.PropertyChanged -= OnControllerChanged;
        }
        if (_layout is { } layout)
        {
            layout.PropertyChanged -= OnLayoutChanged;
        }
        AppSettings.Shared.PropertyChanged -= OnSettingsChanged;
        _controller = null;
        _layout = null;
    }

    public void SetAvailableWidth(double width)
    {
        var pitch = (_isCompact ? 28 : 40) + ItemSpacing;
        var slots = width > pitch ? Math.Min(MaximumSlots, (int)Math.Floor((width - pitch) / pitch)) : 0;
        if (slots != Slots)
        {
            Slots = slots;
            Rebuild();
        }
    }

    private void TrackFlyout(FlyoutBase flyout)
    {
        flyout.Opened += (_, _) =>
        {
            if (_openFlyouts.Add(flyout))
            {
                FlyoutStateChanged?.Invoke(this, EventArgs.Empty);
            }
        };
        flyout.Closed += (_, _) =>
        {
            if (_openFlyouts.Remove(flyout))
            {
                FlyoutStateChanged?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    private void OnLayoutChanged(object? sender, PropertyChangedEventArgs e) => Rebuild();

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.ShowsDebugInfo))
        {
            Rebuild();
        }
    }

    private void OnControllerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (SessionCommands.AffectsCommands(e.PropertyName))
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        if (_controller is not { } controller)
        {
            return;
        }
        var layout = ToolbarLayout.ForPlatform(controller.Info.Platform);
        if (!ReferenceEquals(layout, _layout))
        {
            if (_layout is { } previous)
            {
                previous.PropertyChanged -= OnLayoutChanged;
            }
            _layout = layout;
            layout.PropertyChanged += OnLayoutChanged;
        }

        var inBar = layout.Plan(command => command.IsAvailable(controller), Slots).InBar;
        if (Items.Select(item => item.Command).SequenceEqual(inBar))
        {
            foreach (var item in Items)
            {
                item.Refresh();
            }
            return;
        }
        Items.Clear();
        foreach (var command in inBar)
        {
            var item = new SessionCommandItem(command, controller, _isCompact);
            if (item.Flyout is { } flyout)
            {
                TrackFlyout(flyout);
            }
            Items.Add(item);
        }
    }
}
