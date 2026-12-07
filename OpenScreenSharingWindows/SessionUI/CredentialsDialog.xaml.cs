using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Home;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class CredentialsDialog : ContentDialog, INotifyPropertyChanged, IDisposable
{
    private readonly SessionController _controller;
    private string _username;
    private string _password = "";
    private CancellationTokenSource? _check;
    private SessionCredentials? _result;
    private bool _hasOpened;

    public CredentialsDialog(SessionController controller, CredentialPrompt prompt)
    {
        _controller = controller;
        Prompt = prompt;
        ComputerName = controller.Title;
        _username = prompt.Username;
        Remember = prompt.Remembers;
        AsksForUsername = prompt.Form is CredentialPromptForm.AccountForm;
        AllowsRequest = prompt.Form is CredentialPromptForm.AccountForm { AllowsRequest: true };
        OtherAccounts = prompt.Server.Authentication.Account ? SavedAccountItem.FromStore(prompt.ComputerID) : [];
        InitializeComponent();
        Form.Submitted += OnFormSubmitted;
        Form.SavedAccountClick += OnOtherAccountClick;
        DialogQueue.TrackRootSize(this, size =>
        {
            ContentPanel.Width = Math.Clamp(size.Width - 96, 272, 420);
            ContentScroll.MaxHeight = Math.Clamp(size.Height - 200, 160, 520);
        });
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CredentialPrompt Prompt { get; }

    public string ComputerName { get; }

    public bool AsksForUsername { get; }

    public bool AllowsRequest { get; }

    public List<SavedAccountItem> OtherAccounts { get; }

    public bool Remember { get; set; }

    public string Username
    {
        get => _username;
        set
        {
            _username = value;
            Notify(nameof(CanSignIn));
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            _password = value;
            Notify(nameof(CanSignIn));
        }
    }

    public bool IsSigningIn => _check is not null;

    public bool CanSignIn => _check is null && (AsksForUsername ? TrimmedUsername.Length > 0 : _password.Length > 0);

    public string PromptMessage =>
        AsksForUsername
            ? L.Tr("Enter the user name and password to sign in to “{0}”.", ComputerName)
            : L.Tr("Enter the password to sign in to “{0}”.", ComputerName);

    public SetupProblem? Problem =>
        Prompt.Failed ? new SetupProblem(SessionAlerts.IncorrectCredentialsMessage(AsksForUsername), Prompt.ErrorMessage) : null;

    private string TrimmedUsername => _username.Trim();

    private void Notify(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void SetChecking(CancellationTokenSource? check)
    {
        _check = check;
        Notify(nameof(IsSigningIn));
        Notify(nameof(CanSignIn));
    }

    private SessionCredentials EnteredCredentials() =>
        AsksForUsername ? SessionCredentials.Account(TrimmedUsername, _password) : SessionCredentials.VncPassword(_password);

    private void Finish(SessionCredentials credentials)
    {
        _result = credentials;
        DialogQueue.Close(this);
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (_hasOpened)
        {
            return;
        }
        _hasOpened = true;
        Form.FocusFirstField();
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) =>
        _result = EnteredCredentials();

    private void OnFormSubmitted()
    {
        if (CanSignIn)
        {
            Finish(EnteredCredentials());
        }
    }

    private void OnAskForPermissionClick(object sender, RoutedEventArgs e) =>
        Finish(SessionCredentials.AskForPermission(TrimmedUsername));

    private async void OnOtherAccountClick(SavedAccountItem item)
    {
        if (_check is not null)
        {
            return;
        }
        var account = item.Credentials;
        using var check = new CancellationTokenSource();
        SetChecking(check);
        ProbeResult<LoginCheckResult> result;
        try
        {
            result = await ServerProber.CheckLoginAsync(Prompt.Server, account, Prompt.AllowsUnverifiedLogin, check.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_check, check))
            {
                SetChecking(null);
            }
        }
        if (check.IsCancellationRequested)
        {
            return;
        }
        if (result is ProbeResult<LoginCheckResult>.Failure { Error: var failure } &&
            failure.Kind is not SessionFailureKind.UnverifiedServer and not SessionFailureKind.CertificateChanged)
        {
            if (DialogQueue.For(this) is { } queue)
            {
                await queue.ShowAlertAsync(failure.Alert(ComputerName, Prompt.Server.RemoteProtocol), XamlRoot);
            }
            return;
        }
        Finish(account);
    }

    public void Dispose()
    {
        _check?.Cancel();
        if (_result is { } credentials)
        {
            _controller.SubmitCredentials(credentials, Remember);
        }
        else
        {
            _controller.CancelCredentials();
        }
    }
}
