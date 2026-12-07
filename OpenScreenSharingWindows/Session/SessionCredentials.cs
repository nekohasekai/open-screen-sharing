namespace Io.Nekohasekai.ScreenSharing.Session;

public abstract record SessionCredentials
{
    private SessionCredentials(string username = "")
    {
        Username = username;
    }

    public string Username { get; init; }

    public sealed record AccountCredentials : SessionCredentials
    {
        public AccountCredentials(string username, string password) : base(username)
        {
            Password = password;
        }

        public string Password { get; init; }
    }

    public sealed record VncPasswordCredentials(string Password) : SessionCredentials;

    public sealed record AskForPermissionCredentials : SessionCredentials
    {
        public AskForPermissionCredentials(string username) : base(username)
        {
        }
    }

    public sealed record NoAuthenticationCredentials : SessionCredentials;

    public static SessionCredentials Account(string username, string password) =>
        new AccountCredentials(username, password);

    public static SessionCredentials VncPassword(string password) =>
        new VncPasswordCredentials(password);

    public static SessionCredentials AskForPermission(string username = "") =>
        new AskForPermissionCredentials(username);

    public static SessionCredentials NoAuthentication { get; } = new NoAuthenticationCredentials();

    public (string Username, string Password)? AccountInfo =>
        this is AccountCredentials account ? (account.Username, account.Password) : null;
}

public readonly record struct ServerAuthentication(
    bool Account,
    bool RequestPermission,
    bool VncPassword,
    bool NoPassword)
{
    public SessionCredentials? OpenCredentials =>
        NoPassword ? SessionCredentials.NoAuthentication : null;
}
