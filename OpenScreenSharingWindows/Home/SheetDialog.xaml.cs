using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class SheetDialog : ContentDialog, IQueuedDialog, INotifyPropertyChanged, IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private SheetPage _currentPage = null!;
    private bool _browsesNearby;

    public SheetDialog(Type rootPage, object? parameter)
    {
        Lifetime = _lifetime.Token;
        InitializeComponent();
        DialogQueue.TrackRootSize(this, size =>
        {
            RootGrid.Width = Math.Clamp(size.Width - 96, 280, 500);
            PageFrame.MaxHeight = Math.Clamp(size.Height - 228, 180, 480);
        });
        PageFrame.Navigate(rootPage, new SheetNavigation(this, parameter), new SuppressNavigationTransitionInfo());
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SheetPage CurrentPage
    {
        get => _currentPage;
        private set
        {
            _currentPage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentPage)));
        }
    }

    public CancellationToken Lifetime { get; }

    public void Push(Type pageType, object? parameter)
    {
        PageFrame.Navigate(pageType, new SheetNavigation(this, parameter), new SlideNavigationTransitionInfo
        {
            Effect = SlideNavigationTransitionEffect.FromRight,
        });
    }

    public void GoBack()
    {
        if (PageFrame.CanGoBack)
        {
            PageFrame.GoBack(new SlideNavigationTransitionInfo
            {
                Effect = SlideNavigationTransitionEffect.FromLeft,
            });
            return;
        }
        Dismiss();
    }

    public void Dismiss()
    {
        if (Lifetime.IsCancellationRequested)
        {
            return;
        }
        _lifetime.Cancel();
        UiDispatcher.Post(() => DialogQueue.Close(this));
    }

    public void BrowseNearby()
    {
        if (_browsesNearby)
        {
            return;
        }
        _browsesNearby = true;
        NearbyBrowser.Shared.Start();
    }

    public Task ShowAlertAsync(AlertState alert) =>
        DialogQueue.For(this).ShowAlertAsync(alert);

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        if (_browsesNearby)
        {
            _browsesNearby = false;
            NearbyBrowser.Shared.Stop();
        }
    }

    private void OnFrameNavigated(object sender, NavigationEventArgs e) => CurrentPage = (SheetPage)e.Content;

    private void OnBackActionClick(object sender, RoutedEventArgs e) => CurrentPage.OnBackButtonClick();

    private void OnPrimaryActionClick(object sender, RoutedEventArgs e) => CurrentPage.OnPrimaryButtonClick();

    private void OnCloseActionClick(object sender, RoutedEventArgs e) => CurrentPage.OnCloseButtonClick();

    private void OnDialogKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || e.Key != VirtualKey.Enter || !EventModifiers.Current.IsEmpty)
        {
            return;
        }
        if (IsInsideInteractiveControl(e.OriginalSource as DependencyObject))
        {
            return;
        }
        if (CurrentPage.IsPrimaryButtonEnabled && !string.IsNullOrEmpty(CurrentPage.PrimaryButtonText))
        {
            e.Handled = true;
            CurrentPage.OnPrimaryButtonClick();
        }
    }

    public void OnClosing(ContentDialogClosingEventArgs args)
    {
        if (Lifetime.IsCancellationRequested)
        {
            return;
        }
        args.Cancel = true;
        UiDispatcher.Post(CurrentPage.OnCloseButtonClick);
    }

    private bool IsInsideInteractiveControl(DependencyObject? source) =>
        source.AncestorsAndSelf()
            .TakeWhile(current => !ReferenceEquals(current, this))
            .Any(current => current is ButtonBase or ComboBox or ListViewItem or MenuFlyoutItem or TextBox { AcceptsReturn: true });
}
