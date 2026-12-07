namespace Io.Nekohasekai.ScreenSharing.Session;

public abstract record CredentialPromptForm
{
    private CredentialPromptForm()
    {
    }

    public sealed record AccountForm(bool AllowsRequest) : CredentialPromptForm;
    public sealed record PasswordForm : CredentialPromptForm;

    public static CredentialPromptForm Account(bool allowsRequest) => new AccountForm(allowsRequest);
    public static CredentialPromptForm Password { get; } = new PasswordForm();
}

public sealed record CredentialPrompt(
    Guid Id,
    CredentialPromptForm Form,
    string Username,
    bool Remembers,
    bool Failed,
    string ErrorMessage,
    ProbedServer Server,
    Guid ComputerID,
    bool AllowsUnverifiedLogin);
