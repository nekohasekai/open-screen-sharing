using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class SettingsGroup : ItemsControl
{
    public SettingsGroup()
    {
        DefaultStyleKey = typeof(SettingsGroup);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        var border = (Border)GetTemplateChild("RootBorder");
        var presenter = (FrameworkElement)GetTemplateChild("ItemsPresenter");
        var visual = ElementCompositionPreview.GetElementVisual(presenter);
        var clip = visual.Compositor.CreateRoundedRectangleGeometry();
        var radius = (float)Math.Max(0, border.CornerRadius.TopLeft - border.BorderThickness.Top);
        clip.CornerRadius = new Vector2(radius, radius);
        visual.Clip = visual.Compositor.CreateGeometricClip(clip);
        presenter.SizeChanged += (_, e) => clip.Size = new Vector2((float)e.NewSize.Width, (float)e.NewSize.Height);
    }

    protected override DependencyObject GetContainerForItemOverride() => new SettingsGroupItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is SettingsGroupItem;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        ((SettingsGroupItem)element).Group = this;
        UpdateDividers();
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        base.ClearContainerForItemOverride(element, item);
        ((SettingsGroupItem)element).Group = null;
        UpdateDividers();
    }

    protected override void OnItemsChanged(object e)
    {
        base.OnItemsChanged(e);
        UpdateDividers();
    }

    internal void UpdateDividers()
    {
        var hasVisibleAbove = false;
        for (var index = 0; index < Items.Count; index++)
        {
            if (ContainerFromIndex(index) is not SettingsGroupItem item)
            {
                continue;
            }
            var isVisible = item.Content is not UIElement content || content.Visibility == Visibility.Visible;
            item.ShowsDivider = hasVisibleAbove && isVisible;
            hasVisibleAbove |= isVisible;
        }
    }
}

public sealed partial class SettingsGroupItem : ContentControl
{
    private UIElement? _divider;
    private bool _showsDivider;
    private UIElement? _observedContent;
    private long _visibilityToken;

    public SettingsGroupItem()
    {
        DefaultStyleKey = typeof(SettingsGroupItem);
    }

    internal SettingsGroup? Group { get; set; }

    internal bool ShowsDivider
    {
        get => _showsDivider;
        set
        {
            _showsDivider = value;
            if (_divider is not null)
            {
                _divider.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _divider = (UIElement)GetTemplateChild("Divider");
        ShowsDivider = _showsDivider;
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        _observedContent?.UnregisterPropertyChangedCallback(VisibilityProperty, _visibilityToken);
        _observedContent = newContent as UIElement;
        if (_observedContent is not null)
        {
            _visibilityToken = _observedContent.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => Group?.UpdateDividers());
        }
        Group?.UpdateDividers();
    }
}
