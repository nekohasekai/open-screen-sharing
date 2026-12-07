using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public partial class SettingsPage : Page
{
    private bool _isAttached;

    public SettingsPage()
    {
        NavigationCacheMode = NavigationCacheMode.Enabled;
        Loaded += (_, _) => SetAttached(true);
        Unloaded += (_, _) => SetAttached(false);
    }

    internal DialogQueue Dialogs { get; set; } = null!;

    internal void SetAttached(bool attached)
    {
        if (_isAttached == attached)
        {
            return;
        }
        _isAttached = attached;
        if (attached)
        {
            OnAttached();
        }
        else
        {
            OnDetached();
        }
    }

    protected virtual void OnAttached()
    {
    }

    protected virtual void OnDetached()
    {
    }
}
