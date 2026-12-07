using System.ComponentModel;
using System.Runtime.CompilerServices;
using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed record SheetNavigation(SheetDialog Sheet, object? Parameter);

public partial class SheetPage : Page, INotifyPropertyChanged
{
    private string _sheetTitle = "";
    private string _primaryButtonText = "";
    private string _closeButtonText = "";
    private bool _isPrimaryButtonEnabled = true;
    private bool _showsBackButton;
    private CancellationTokenSource? _task;

    public event PropertyChangedEventHandler? PropertyChanged;

    public SheetDialog Sheet { get; private set; } = null!;

    public string SheetTitle
    {
        get => _sheetTitle;
        protected set => SetProperty(ref _sheetTitle, value);
    }

    public string PrimaryButtonText
    {
        get => _primaryButtonText;
        protected set => SetProperty(ref _primaryButtonText, value);
    }

    public string CloseButtonText
    {
        get => _closeButtonText;
        protected set => SetProperty(ref _closeButtonText, value);
    }

    public bool IsPrimaryButtonEnabled
    {
        get => _isPrimaryButtonEnabled;
        protected set => SetProperty(ref _isPrimaryButtonEnabled, value);
    }

    public bool ShowsBackButton
    {
        get => _showsBackButton;
        protected set => SetProperty(ref _showsBackButton, value);
    }

    public bool IsRunning => _task is not null;

    public bool IsIdle => _task is null;

    public virtual void OnPrimaryButtonClick()
    {
    }

    public virtual void OnBackButtonClick() => Sheet.GoBack();

    public virtual void OnCloseButtonClick()
    {
        if (ShowsBackButton)
        {
            Sheet.Dismiss();
        }
        else
        {
            Sheet.GoBack();
        }
    }

    protected virtual void Open(object? parameter)
    {
    }

    protected virtual void Reopen()
    {
    }

    protected virtual void OnRunningChanged()
    {
    }

    protected sealed override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var navigation = (SheetNavigation)e.Parameter;
        Sheet = navigation.Sheet;
        if (e.NavigationMode == NavigationMode.New)
        {
            Open(navigation.Parameter);
        }
        else
        {
            Reopen();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        if (e.NavigationMode == NavigationMode.Back)
        {
            CancelTask();
        }
    }

    protected async void RunTask(Func<CancellationToken, Task<Action?>> task)
    {
        if (_task is not null)
        {
            return;
        }
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Sheet.Lifetime);
        SetTask(cancellation);
        Action? complete;
        try
        {
            complete = await task(cancellation.Token);
        }
        catch (Exception error) when (!cancellation.IsCancellationRequested)
        {
            complete = () => _ = Sheet.ShowAlertAsync(AlertState.Failure(L.Tr("Connection Failed"), error));
        }
        catch when (cancellation.IsCancellationRequested)
        {
            complete = null;
        }
        if (!ReferenceEquals(_task, cancellation))
        {
            return;
        }
        SetTask(null);
        if (!cancellation.IsCancellationRequested)
        {
            complete?.Invoke();
        }
    }

    protected void CancelTask()
    {
        if (_task is not { } task)
        {
            return;
        }
        SetTask(null);
        task.Cancel();
    }

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void SetTask(CancellationTokenSource? task)
    {
        _task = task;
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsIdle));
        OnRunningChanged();
    }
}
