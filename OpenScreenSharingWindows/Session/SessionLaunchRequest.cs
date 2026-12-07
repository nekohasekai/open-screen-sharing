using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed record SessionLaunchRequest(
    Computer Computer,
    string? Username = null,
    SessionCredentials? Credentials = null,
    ServerAuthentication? Server = null);
