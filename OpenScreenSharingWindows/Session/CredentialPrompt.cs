namespace Io.Nekohasekai.ScreenSharing.Session;

public abstract record CredentialPromptForm
{
    private CredentialPromptForm()
    {
    }

    public sealed record Account(bool AllowsRequest) : CredentialPromptForm;

    public sealed record Password : CredentialPromptForm;
}

public sealed record CredentialPrompt(
    Guid Id,
    CredentialPromptForm Form,
    string Username,
    bool Remembers,
    bool Failed,
    string ErrorMessage,
    ProbedServer Server,
    Guid ComputerId,
    bool AllowsUnverifiedLogin);
