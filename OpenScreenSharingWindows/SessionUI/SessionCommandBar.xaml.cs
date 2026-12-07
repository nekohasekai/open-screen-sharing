using System.Collections.ObjectModel;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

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
    private bool _isFloating;
    private Orientation _orientation = Orientation.Horizontal;
    private FlyoutPlacementMode? _flyoutPlacement;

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

    public bool IsFloating
    {
        get => _isFloating;
        set
        {
            if (_isFloating == value)
            {
                return;
            }
            _isFloating = value;
            ApplyItemStyle();
        }
    }

    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value)
            {
                return;
            }
            _orientation = value;
            Strip.Orientation = value;
            Strip.HorizontalAlignment = value == Orientation.Horizontal ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            ItemsLayout.Orientation = value;
            OrientDivider(MoreDivider, value);
            ApplyItemStyle();
        }
    }

    public static void OrientDivider(Rectangle divider, Orientation orientation)
    {
        var vertical = orientation == Orientation.Vertical;
        divider.Width = vertical ? 14 : 1;
        divider.Height = vertical ? 1 : 14;
        divider.Margin = vertical ? new Thickness(0, 2, 0, 2) : new Thickness(2, 0, 2, 0);
    }

    private void UpdateStripVisibility()
    {
        ItemsList.Visibility = Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MoreDivider.Visibility = _isFloating && Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Size ItemSize =>
        !_isFloating ? new Size(40, 32)
        : _orientation == Orientation.Horizontal ? new Size(ToolbarLayout.FloatingItemLength, ToolbarLayout.FloatingItemThickness)
        : new Size(ToolbarLayout.FloatingItemThickness, ToolbarLayout.FloatingItemLength);

    public FlyoutPlacementMode? FlyoutPlacement
    {
        get => _flyoutPlacement;
        set
        {
            _flyoutPlacement = value;
            if (value is not { } placement)
            {
                return;
            }
            foreach (var flyout in Items.Select(item => item.Flyout).Append(MoreButton.Flyout))
            {
                if (flyout is not null)
                {
                    flyout.Placement = placement;
                }
            }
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
        var pitch = ItemSize.Width + ItemSpacing;
        var slots = width > pitch ? Math.Min(MaximumSlots, (int)Math.Floor((width - pitch) / pitch)) : 0;
        SetSlots(slots);
    }

    public void SetSlots(int slots)
    {
        var clamped = Math.Clamp(slots, 0, MaximumSlots);
        if (clamped != Slots)
        {
            Slots = clamped;
            Rebuild();
        }
    }

    private void ApplyItemStyle()
    {
        var size = ItemSize;
        MoreButton.Width = size.Width;
        MoreButton.Height = size.Height;
        MoreButton.CornerRadius = new CornerRadius(_isFloating ? ToolbarLayout.FloatingItemCornerRadius : 4);
        MoreIcon.FontSize = _isFloating ? ToolbarLayout.FloatingIconSize : 16;
        Rebuild(forceRecreate: true);
    }

    private void TrackFlyout(FlyoutBase flyout)
    {
        if (_flyoutPlacement is { } placement)
        {
            flyout.Placement = placement;
        }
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

    private void Rebuild(bool forceRecreate = false)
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
        if (!forceRecreate && Items.Select(item => item.Command).SequenceEqual(inBar))
        {
            foreach (var item in Items)
            {
                item.Refresh();
            }
            UpdateStripVisibility();
            return;
        }
        Items.Clear();
        foreach (var command in inBar)
        {
            var item = new SessionCommandItem(command, controller, ItemSize, _isFloating);
            if (item.Flyout is { } flyout)
            {
                TrackFlyout(flyout);
            }
            Items.Add(item);
        }
        UpdateStripVisibility();
    }
}
