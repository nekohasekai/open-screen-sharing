using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Io.Nekohasekai.ScreenSharing.App;

public static class VisualTree
{
    public static IEnumerable<DependencyObject> AncestorsAndSelf(this DependencyObject? element)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            yield return current;
        }
    }
}
