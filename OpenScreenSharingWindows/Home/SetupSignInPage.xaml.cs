using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Io.Nekohasekai.ScreenSharing.SessionUI;
using Microsoft.UI.Xaml;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed record SetupSignInContext(ConnectionSetup Setup, NewComputerDraft Draft);

public sealed partial class SetupSignInPage : SheetPage
{
    private SetupSignInContext _context = null!;
    private string _username = "";
    private string _password = "";
    private SetupProblem? _problem;
    private List<SavedAccountItem> _savedAccounts = [];

    public SetupSignInPage()
    {
        InitializeComponent();
        Form.Submitted += OnPrimaryButtonClick;
        Form.SavedAccountClick += OnSavedAccountClick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value))
            {
                Problem = null;
                UpdateState();
            }
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value ?? ""))
            {
                Problem = null;
                UpdateState();
            }
        }
    }

    public SetupProblem? Problem
    {
        get => _problem;
        private set => SetProperty(ref _problem, value);
    }

    public bool AsksForUsername => _context.Draft.Server.Authentication.Account;

    public string Hint => AsksForUsername
        ? L.Tr("Enter the user name and password to sign in to “{0}”.", _context.Draft.Name)
        : L.Tr("Enter the password to sign in to “{0}”.", _context.Draft.Name);

    public List<SavedAccountItem> SavedAccounts => _savedAccounts;

    private string TrimmedUsername => _username.Trim();

    private bool IsValid => AsksForUsername ? TrimmedUsername.Length > 0 : _password.Length > 0;

    protected override void Open(object? parameter)
    {
        _context = (SetupSignInContext)parameter!;
        _problem = null;
        _username = _context.Draft.Username;
        _password = _context.Draft.Password;
        _savedAccounts = AsksForUsername ? SavedAccountItem.FromStore() : [];
        SheetTitle = _context.Draft.Name;
        ShowsBackButton = true;
        PrimaryButtonText = L.Tr("Next");
        CloseButtonText = L.Tr("Cancel");
        OnPropertyChanged(string.Empty);
        UpdateState();
    }

    public override void OnPrimaryButtonClick()
    {
        if (!IsValid)
        {
            return;
        }
        var credentials = AsksForUsername
            ? SessionCredentials.Account(TrimmedUsername, _password)
            : SessionCredentials.VncPassword(_password);
        Attempt(credentials, failure =>
        {
            Problem = SetupProblem.From(failure, _context.Draft.Name, _context.Draft.Server.RemoteProtocol, AsksForUsername);
            if (failure.Kind == SessionFailureKind.AuthenticationFailed)
            {
                Form.FocusPassword();
            }
        });
    }

    protected override void OnRunningChanged() => UpdateState();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ComputerStore.Shared.ComputersChanged += OnSavedComputersChanged;
        OnSavedComputersChanged(null, ComputerStore.Shared.Computers);
        Form.FocusFirstField();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        ComputerStore.Shared.ComputersChanged -= OnSavedComputersChanged;

    private void OnSavedComputersChanged(object? sender, IReadOnlyList<Computer> e)
    {
        _savedAccounts = AsksForUsername ? SavedAccountItem.FromStore() : [];
        OnPropertyChanged(nameof(SavedAccounts));
    }

    private void OnSavedAccountClick(SavedAccountItem item) =>
        Attempt(item.Credentials, failure =>
            _ = Sheet.ShowAlertAsync(failure.Alert(_context.Draft.Name, _context.Draft.Server.RemoteProtocol)));

    private void UpdateState() => IsPrimaryButtonEnabled = IsIdle && IsValid;

    private void Attempt(SessionCredentials attempted, Action<SessionFailure> onFailure)
    {
        if (IsRunning)
        {
            return;
        }
        Problem = null;
        var context = _context;
        RunTask(async token =>
        {
            var result = await ServerProber.CheckLoginAsync(context.Draft.Server, attempted, cancellationToken: token);
            if (result is ProbeResult<LoginCheckResult>.Failure { Error: var failure } &&
                failure.Kind != SessionFailureKind.UnverifiedServer)
            {
                return () => onFailure(failure);
            }
            var check = (result as ProbeResult<LoginCheckResult>.Success)?.Value ??
                        new LoginCheckResult(SupportsHighPerformance: false, Fingerprint: "");
            return () =>
            {
                if (attempted.AccountInfo is { } account)
                {
                    Username = account.Username;
                    Password = account.Password;
                }
                else if (attempted is SessionCredentials.VncPasswordCredentials vnc)
                {
                    Password = vnc.Password;
                }
                context.Setup.ShowAddresses(Sheet, context.Draft.SignedIn(attempted, check));
            };
        });
    }
}
