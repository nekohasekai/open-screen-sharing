using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.Win32;

namespace Io.Nekohasekai.ScreenSharing.Update;

public enum InstallationScope
{
    Portable,
    CurrentUser,
    AllUsers,
}

public static class Installation
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenScreenSharing";

    public static InstallationScope Scope { get; } =
        AppDirectory.IsPortable ? InstallationScope.Portable
        : InstalledAt(Registry.CurrentUser) ? InstallationScope.CurrentUser
        : InstalledAt(Registry.LocalMachine) ? InstallationScope.AllUsers
        : InstallationScope.Portable;

    private static bool InstalledAt(RegistryKey root)
    {
        using var key = root.OpenSubKey(UninstallKey);
        return key?.GetValue("InstallLocation") is string location &&
               string.Equals(
                   Path.TrimEndingDirectorySeparator(Path.GetFullPath(location)),
                   Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
                   StringComparison.OrdinalIgnoreCase);
    }
}
