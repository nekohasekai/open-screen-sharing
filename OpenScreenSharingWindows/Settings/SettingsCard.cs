using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class SettingsCard : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, OnStatePropertyChanged));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, OnStatePropertyChanged));

    public static readonly DependencyProperty ActionGlyphProperty = DependencyProperty.Register(
        nameof(ActionGlyph), typeof(string), typeof(SettingsCard), new PropertyMetadata(null, OnStatePropertyChanged));

    public static readonly DependencyProperty IsClickEnabledProperty = DependencyProperty.Register(
        nameof(IsClickEnabled), typeof(bool), typeof(SettingsCard), new PropertyMetadata(false, OnStatePropertyChanged));

    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(
        nameof(IsBusy), typeof(bool), typeof(SettingsCard), new PropertyMetadata(false, OnStatePropertyChanged));

    public static readonly DependencyProperty FlyoutProperty = DependencyProperty.Register(
        nameof(Flyout), typeof(FlyoutBase), typeof(SettingsCard), new PropertyMetadata(null, OnFlyoutChanged));

    public static readonly DependencyProperty TrailingContentProperty = DependencyProperty.Register(
        nameof(TrailingContent), typeof(object), typeof(SettingsCard), new PropertyMetadata(null, OnStatePropertyChanged));

    private Button? _cardButton;
    private UIElement? _glyphIcon;
    private UIElement? _headerText;
    private UIElement? _actionIcon;
    private UIElement? _trailingPresenter;
    private FrameworkElement? _contentPresenter;
    private Grid? _cardContentGrid;
    private ProgressRing? _busyRing;

    public SettingsCard()
    {
        DefaultStyleKey = typeof(SettingsCard);
        IsEnabledChanged += (_, _) => VisualStateManager.GoToState(this, IsEnabled ? "Normal" : "Disabled", false);
    }

    public event RoutedEventHandler? Click;

    public string? Header
    {
        get => (string?)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string? ActionGlyph
    {
        get => (string?)GetValue(ActionGlyphProperty);
        set => SetValue(ActionGlyphProperty, value);
    }

    public bool IsClickEnabled
    {
        get => (bool)GetValue(IsClickEnabledProperty);
        set => SetValue(IsClickEnabledProperty, value);
    }

    public bool IsBusy
    {
        get => (bool)GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public FlyoutBase? Flyout
    {
        get => (FlyoutBase?)GetValue(FlyoutProperty);
        set => SetValue(FlyoutProperty, value);
    }

    public object? TrailingContent
    {
        get => GetValue(TrailingContentProperty);
        set => SetValue(TrailingContentProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        if (_cardButton is not null)
        {
            _cardButton.Click -= OnCardButtonClick;
            _cardButton.Flyout = null;
        }
        base.OnApplyTemplate();
        _cardButton = (Button)GetTemplateChild("CardButton");
        _glyphIcon = (UIElement)GetTemplateChild("GlyphIcon");
        _headerText = (UIElement)GetTemplateChild("HeaderText");
        _actionIcon = (UIElement)GetTemplateChild("ActionIcon");
        _trailingPresenter = (UIElement)GetTemplateChild("TrailingPresenter");
        _contentPresenter = (FrameworkElement)GetTemplateChild("ContentPresenter");
        _cardContentGrid = (Grid)GetTemplateChild("CardContentGrid");
        _busyRing = null;
        _cardButton.Click += OnCardButtonClick;
        _trailingPresenter.PointerEntered += OnTrailingPointerEntered;
        _trailingPresenter.PointerExited += OnTrailingPointerExited;
        _cardButton.Flyout = Flyout;
        if (!IsEnabled)
        {
            VisualStateManager.GoToState(this, "Disabled", false);
        }
        UpdateParts();
    }

    private void OnCardButtonClick(object sender, RoutedEventArgs e) => Click?.Invoke(this, e);

    private void OnTrailingPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (IsClickEnabled && IsEnabled && _cardButton is { } button)
        {
            VisualStateManager.GoToState(button, "PointerOver", false);
        }
    }

    private void OnTrailingPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (IsClickEnabled && _cardButton is { } button)
        {
            VisualStateManager.GoToState(button, "Normal", false);
        }
    }

    private static void OnFlyoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (((SettingsCard)d)._cardButton is { } button)
        {
            button.Flyout = e.NewValue as FlyoutBase;
        }
    }

    private static void OnStatePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SettingsCard)d).UpdateParts();

    private void UpdateParts()
    {
        if (_cardButton is null)
        {
            return;
        }
        var hasHeader = !string.IsNullOrEmpty(Header);
        _cardButton.Visibility = Visible(IsClickEnabled);
        _cardContentGrid!.IsHitTestVisible = !IsClickEnabled;
        AutomationProperties.SetName(_cardButton, hasHeader ? Header! : AutomationProperties.GetName(this));
        _glyphIcon!.Visibility = Visible(!IsBusy && !string.IsNullOrEmpty(Glyph));
        if (IsBusy && _busyRing is null)
        {
            var glyph = (TextBlock)_glyphIcon;
            _busyRing = new ProgressRing
            {
                Width = glyph.FontSize,
                Height = glyph.FontSize,
                Margin = glyph.Margin,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _cardContentGrid.Children.Add(_busyRing);
        }
        if (_busyRing is not null)
        {
            _busyRing.IsActive = IsBusy;
            _busyRing.Visibility = Visible(IsBusy);
        }
        _headerText!.Visibility = Visible(hasHeader);
        _actionIcon!.Visibility = Visible(IsClickEnabled && !string.IsNullOrEmpty(ActionGlyph));
        _trailingPresenter!.Visibility = Visible(TrailingContent is not null);
        Grid.SetColumn(_contentPresenter!, hasHeader ? 2 : 1);
        Grid.SetColumnSpan(_contentPresenter!, hasHeader ? 1 : 2);
    }

    private static Visibility Visible(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
