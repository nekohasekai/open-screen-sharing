using Microsoft.UI.Xaml;

namespace Io.Nekohasekai.ScreenSharing;

public static class PageHeader
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.RegisterAttached(
        "Title", typeof(string), typeof(PageHeader), new PropertyMetadata(null));

    public static readonly DependencyProperty ActionsProperty = DependencyProperty.RegisterAttached(
        "Actions", typeof(UIElement), typeof(PageHeader), new PropertyMetadata(null));

    public static string? GetTitle(DependencyObject element) => (string?)element.GetValue(TitleProperty);

    public static void SetTitle(DependencyObject element, string? value) => element.SetValue(TitleProperty, value);

    public static UIElement? GetActions(DependencyObject element) => (UIElement?)element.GetValue(ActionsProperty);

    public static void SetActions(DependencyObject element, UIElement? value) => element.SetValue(ActionsProperty, value);
}
