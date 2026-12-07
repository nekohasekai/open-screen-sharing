using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class SettingsView : UserControl, IDisposable
{
    private readonly DialogQueue _dialogs;

    public SettingsView(DialogQueue dialogs)
    {
        _dialogs = dialogs;
        InitializeComponent();
        ContentFrame.Navigate(typeof(SettingsRootPage));
    }

    public event EventHandler? Navigated;

    public bool CanGoBack => ContentFrame.CanGoBack;

    public Page? CurrentPage => ContentFrame.Content as Page;

    public void GoBack()
    {
        if (ContentFrame.CanGoBack)
        {
            ContentFrame.GoBack();
        }
    }

    public void PopToRoot()
    {
        if (!ContentFrame.CanGoBack)
        {
            return;
        }
        while (ContentFrame.BackStack.Count > 1)
        {
            ContentFrame.BackStack.RemoveAt(ContentFrame.BackStack.Count - 1);
        }
        ContentFrame.GoBack();
    }

    public void Dispose() => (ContentFrame.Content as SettingsPage)?.SetAttached(false);

    private void OnFrameNavigated(object sender, NavigationEventArgs e)
    {
        if (e.Content is SettingsPage page)
        {
            page.Dialogs = _dialogs;
        }
        Navigated?.Invoke(this, EventArgs.Empty);
    }
}
