namespace Io.Nekohasekai.ScreenSharing.Session;

public abstract record SessionCredentials
{
    private SessionCredentials(string username)
    {
        Username = username;
    }

    public string Username { get; init; }

    public sealed record Account(string Username, string Password) : SessionCredentials(Username);

    public sealed record VncPassword(string Password) : SessionCredentials("");

    public sealed record AskForPermission(string Username) : SessionCredentials(Username);

    public sealed record NoAuthentication() : SessionCredentials("");
}
