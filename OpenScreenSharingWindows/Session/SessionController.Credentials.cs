using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private NetworkConfiguration _networkConfiguration = new();
    private CredentialPrompt? _credentialPrompt;
    private ServerAuthentication? _server;
    private ComputerAddress _activeAddress;
    private CancellationTokenSource? _probeCts;
    private string _trustedFingerprint = "";
    private bool _allowsUnverifiedLogin;
    private PasswordUpdate _passwordUpdate = PasswordUpdate.Keep;
    private string _username = "";
    private bool _remembersPassword;

    public CredentialPrompt? CurrentCredentialPrompt
    {
        get => _credentialPrompt;
        private set
        {
            if (Equals(_credentialPrompt, value))
            {
                return;
            }
            _credentialPrompt = value;
            Notify(nameof(CurrentCredentialPrompt));
        }
    }

    private IReadOnlyList<ComputerEndpoint> ConfiguredEndpoints()
    {
        if (_store.Computer(_computerId) is { } computer)
        {
            return computer.Endpoints;
        }
        return [new ComputerEndpoint(Guid.NewGuid(), _activeAddress, _networkConfiguration)];
    }

    private void AskForCredentials(string username, SessionFailure? failure = null)
    {
        Phase = SessionPhase.Connecting;
        var endpoints = ConfiguredEndpoints();
        if (_server is { } knownServer && (failure is not null || endpoints.Count <= 1))
        {
            if (failure is null && endpoints.Count > 0)
            {
                _activeAddress = endpoints[0].Address;
                _networkConfiguration = endpoints[0].NetworkConfiguration;
            }
            PresentCredentialPrompt(
                knownServer,
                new ComputerEndpoint(Guid.NewGuid(), _activeAddress, _networkConfiguration),
                username,
                failure);
            return;
        }

        if (endpoints.Count > 1)
        {
            var trusted = _trustedFingerprint;
            _ = ResolveAsync();

            async Task ResolveAsync()
            {
                var result = await ProbeAsync(token => ServerProber.ResolveRouteAsync(endpoints, Route.RemoteProtocol, trusted, cancellationToken: token));
                if (_phase is not SessionPhase.ConnectingPhase)
                {
                    return;
                }
                switch (result)
                {
                    case ProbeResult<ResolvedRoute>.Success ok:
                        _activeAddress = ok.Value.Endpoint.Address;
                        _networkConfiguration = ok.Value.Endpoint.NetworkConfiguration;
                        _server = ok.Value.Authentication;
                        PresentCredentialPrompt(ok.Value.Authentication, ok.Value.Endpoint, username, failure);
                        break;
                    case ProbeResult<ResolvedRoute>.Failure err:
                        Phase = SessionPhase.Failed(err.Error);
                        break;
                }
            }
            return;
        }

        var target = endpoints[0];
        _ = ProbeServerAsync();

        async Task ProbeServerAsync()
        {
            var result = await ProbeAsync(token => ServerProber.ProbeAsync(target.Address.Host, target.Address.Port, Route.RemoteProtocol, cancellationToken: token));
            if (_phase is not SessionPhase.ConnectingPhase)
            {
                return;
            }
            switch (result)
            {
                case ProbeResult<ProbedServer>.Success ok:
                    var resolved = new ComputerEndpoint(Guid.NewGuid(), ok.Value.Address, target.NetworkConfiguration);
                    _activeAddress = resolved.Address;
                    _networkConfiguration = resolved.NetworkConfiguration;
                    _server = ok.Value.Authentication;
                    PresentCredentialPrompt(ok.Value.Authentication, resolved, username, failure);
                    break;
                case ProbeResult<ProbedServer>.Failure err:
                    Phase = SessionPhase.Failed(err.Error);
                    break;
            }
        }
    }

    private void PresentCredentialPrompt(
        ServerAuthentication server,
        ComputerEndpoint endpoint,
        string username,
        SessionFailure? failure)
    {
        if (server.OpenCredentials is { } openCreds && failure is null)
        {
            ConnectWith(openCreds, endpoint);
            return;
        }

        CredentialPromptForm form;
        if (server.Account || server.RequestPermission)
        {
            form = CredentialPromptForm.Account(server.RequestPermission);
        }
        else if (server.VncPassword)
        {
            form = CredentialPromptForm.Password;
        }
        else
        {
            Phase = SessionPhase.Failed(new SessionFailure(SessionFailureKind.Unsupported));
            return;
        }

        CurrentCredentialPrompt = new CredentialPrompt(
            Id: Guid.NewGuid(),
            Form: form,
            Username: username,
            Remembers: _remembersPassword,
            Failed: failure is not null,
            ErrorMessage: failure?.Message ?? "",
            Server: new ProbedServer(endpoint.Address, Route.RemoteProtocol, server, _trustedFingerprint),
            ComputerID: _computerId,
            AllowsUnverifiedLogin: _allowsUnverifiedLogin);
    }

    public void SubmitCredentials(SessionCredentials credentials, bool remember)
    {
        CurrentCredentialPrompt = null;
        _passwordUpdate = credentials switch
        {
            SessionCredentials.AccountCredentials account => remember ? new PasswordUpdate.SavePassword(account.Password) : PasswordUpdate.Delete,
            SessionCredentials.VncPasswordCredentials vnc when remember && string.IsNullOrEmpty(_username) => new PasswordUpdate.SavePassword(vnc.Password),
            _ => PasswordUpdate.Keep,
        };
        _remembersPassword = remember;
        ConnectWith(credentials);
    }

    public void CancelCredentials()
    {
        CurrentCredentialPrompt = null;
        Close();
    }

    public void TrustCertificate(string fingerprint)
    {
        _trustedFingerprint = fingerprint;
        SaveToStore(store => store.SetTrustedFingerprint(fingerprint, _computerId));
        Retry();
    }

    public void AllowUnverifiedLogin()
    {
        _allowsUnverifiedLogin = true;
        Retry();
    }
}
