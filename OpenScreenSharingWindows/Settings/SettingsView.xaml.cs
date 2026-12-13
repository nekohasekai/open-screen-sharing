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

    public SettingsPage? CurrentPage { get; private set; }

    public IEnumerable<string?> ParentTitles => ContentFrame.BackStack.Select(PageHeader.GetTitle);

    public void GoBack()
    {
        if (ContentFrame.CanGoBack)
        {
            ContentFrame.GoBack();
        }
    }

    public void GoBackTo(int index)
    {
        var stack = ContentFrame.BackStack;
        if (index >= stack.Count)
        {
            return;
        }
        while (stack.Count > index + 1)
        {
            stack.RemoveAt(stack.Count - 1);
        }
        ContentFrame.GoBack();
    }

    public void Dispose() => CurrentPage?.SetAttached(false);

    private void OnFrameNavigated(object sender, NavigationEventArgs e)
    {
        if (CurrentPage is { } previous && e.NavigationMode is NavigationMode.New or NavigationMode.Forward)
        {
            PageHeader.SetTitle(ContentFrame.BackStack[^1], PageHeader.GetTitle(previous));
        }
        CurrentPage = (SettingsPage)e.Content;
        CurrentPage.Dialogs = _dialogs;
        Navigated?.Invoke(this, EventArgs.Empty);
    }
}
