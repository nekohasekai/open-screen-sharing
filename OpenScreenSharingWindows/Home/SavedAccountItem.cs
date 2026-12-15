using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class SavedAccountItem(Computer computer)
{
    public Computer Computer { get; } = computer;

    public string Name => Computer.DisplayName;

    public string Username => Computer.Username;

    public SessionCredentials Credentials => new SessionCredentials.Account(Computer.Username, Computer.Password);

    public static List<SavedAccountItem> FromStore(Guid? excludingComputerId = null)
    {
        var computers = ComputerStore.Shared.Computers
            .Where(computer => computer.Authenticates && computer.Username.Length > 0 && computer.Password.Length > 0)
            .ToArray();
        var seen = computers
            .Where(computer => computer.Id == excludingComputerId)
            .Select(computer => (computer.Username, computer.Password))
            .ToHashSet();
        return computers
            .Where(computer => seen.Add((computer.Username, computer.Password)))
            .Select(computer => new SavedAccountItem(computer))
            .ToList();
    }
}
