using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

public sealed record StoredComputer(
    string Username,
    string? Password,
    SessionMemory Memory,
    NetworkConfiguration NetworkConfiguration,
    IReadOnlyList<ComputerEndpoint> Endpoints,
    DeviceInfo? Device,
    bool UsesHighPerformance,
    IReadOnlyList<string> KeyboardSources,
    string TrustedFingerprint);

public abstract record PasswordUpdate
{
    private PasswordUpdate()
    {
    }

    public sealed record KeepPassword : PasswordUpdate;

    public sealed record SavePassword(string Password) : PasswordUpdate;

    public sealed record DeletePassword : PasswordUpdate;

    public static PasswordUpdate Keep { get; } = new KeepPassword();

    public static PasswordUpdate Delete { get; } = new DeletePassword();

    public bool IsPending => this is not KeepPassword;
}

public sealed record ConnectionRecord(
    Guid? ComputerID,
    string Name,
    ComputerAddress Address,
    string Username,
    PasswordUpdate Password,
    RemoteProtocol RemoteProtocol,
    bool UsesHighPerformance,
    SessionMemory Memory,
    DeviceInfo? Device);

public sealed class ComputerStore
{
    public static ComputerStore Shared { get; } = new();

    private readonly Lock _gate = new();
    private IReadOnlyList<Computer> _computers = [];

    public event EventHandler<IReadOnlyList<Computer>>? ComputersChanged;

    private ComputerStore()
    {
        try
        {
            _computers = AppDatabase.Shared.Read(session => session.FetchAllComputers());
        }
        catch (Exception error)
        {
            StorageNotice.Shared.Report(L.Tr("Load Failed"), error);
        }
    }

    public IReadOnlyList<Computer> Computers => Volatile.Read(ref _computers);

    public IReadOnlyList<Computer> OrderedComputers
    {
        get
        {
            var positions = new Dictionary<Guid, int>();
            foreach (var (index, id) in AppSettings.Shared.ComputerOrder.Index())
            {
                positions.TryAdd(id, index);
            }
            return Computers.OrderBy(computer => positions.GetValueOrDefault(computer.Id, int.MaxValue)).ToArray();
        }
    }

    public Computer? Computer(Guid id) => Find(Computers, id);

    public Computer? Computer(ComputerAddress address, RemoteProtocol remoteProtocol, string? username) =>
        Matching(Computers, address, remoteProtocol, username);

    public StoredComputer? Stored(Guid id)
    {
        if (Computer(id) is not { } computer)
        {
            return null;
        }
        return new StoredComputer(
            Username: computer.Username,
            Password: computer.Authenticates && computer.UndecryptablePassword is null ? computer.Password : null,
            Memory: computer.Memory,
            NetworkConfiguration: computer.NetworkConfiguration,
            Endpoints: computer.Endpoints,
            Device: string.IsNullOrEmpty(computer.Model) ? null : new DeviceInfo(computer.Model, computer.EnclosureColor),
            UsesHighPerformance: computer.UsesHighPerformance,
            KeyboardSources: computer.KeyboardSources,
            TrustedFingerprint: computer.TrustedFingerprint);
    }

    public Computer Save(Computer computer, Func<Computer, Computer>? modify = null) =>
        Upsert(computers => modify is null ? computer : modify(Find(computers, computer.Id) ?? computer))!;

    public Guid Record(ConnectionRecord connection)
    {
        var username = string.IsNullOrEmpty(connection.Username) ? null : connection.Username;
        return Upsert(computers =>
        {
            var computer = (connection.ComputerID is { } id ? Find(computers, id) : null)
                           ?? Matching(computers, connection.Address, connection.RemoteProtocol, username)
                           ?? new Model.Computer(connection.Name, connection.Address, connection.RemoteProtocol).Remember(connection.Memory);
            if (username is not null && computer.Username != username)
            {
                computer = computer with { Username = username, Password = "", Authenticates = false };
            }
            computer = connection.Password switch
            {
                PasswordUpdate.SavePassword save => computer with { Password = save.Password, Authenticates = true },
                PasswordUpdate.DeletePassword => computer with { Password = "", Authenticates = false },
                _ => computer,
            };
            computer = computer with
            {
                LastConnected = DateTimeOffset.UtcNow,
                RemoteProtocol = connection.RemoteProtocol,
                UsesHighPerformance = connection.UsesHighPerformance,
            };
            return connection.Device is { } device ? computer.Apply(device) : computer;
        })!.Id;
    }

    public void Remember(SessionMemory memory, Guid id) =>
        Update(id, computer => computer.Remember(memory));

    public void SetDevice(DeviceInfo device, Guid id) =>
        Update(id, computer => computer.Apply(device));

    public void SetKeyboardSources(IReadOnlyList<string> sources, Guid id) =>
        Update(id, computer => computer with { KeyboardSources = sources.ToArray() });

    public void SetTrustedFingerprint(string fingerprint, Guid id) =>
        Update(id, computer => computer with { TrustedFingerprint = fingerprint });

    public void SetThumbnail(byte[] thumbnail, Guid id) =>
        Update(id, computer => computer with { Thumbnail = thumbnail });

    public void Delete(Guid id)
    {
        lock (_gate)
        {
            var computers = _computers;
            var index = IndexOf(computers, id);
            AppDatabase.Shared.Write(session => session.DeleteComputer(id));
            if (index < 0)
            {
                return;
            }
            var next = computers.ToList();
            next.RemoveAt(index);
            Volatile.Write(ref _computers, next);
        }
        NotifyComputersChanged();
    }

    private void Update(Guid id, Func<Computer, Computer> modify) =>
        Upsert(computers => Find(computers, id) is { } current ? modify(current) : null);

    private Computer? Upsert(Func<IReadOnlyList<Computer>, Computer?> change)
    {
        Computer saved;
        lock (_gate)
        {
            var computers = _computers;
            if (change(computers) is not { } computer)
            {
                return null;
            }
            var index = IndexOf(computers, computer.Id);
            var previous = index >= 0 ? computers[index] : null;
            if (computer == previous)
            {
                return previous;
            }
            Computer? stored = null;
            AppDatabase.Shared.Write(session =>
            {
                session.SaveComputer(computer);
                stored = session.FetchComputer(computer.Id);
            });
            saved = stored ?? computer;
            if (saved == previous)
            {
                return saved;
            }
            var next = computers.ToList();
            if (previous is not null && previous.CreatedAt == saved.CreatedAt)
            {
                next[index] = saved;
            }
            else
            {
                if (index >= 0)
                {
                    next.RemoveAt(index);
                }
                var position = next.FindIndex(existing => existing.CreatedAt > saved.CreatedAt);
                next.Insert(position < 0 ? next.Count : position, saved);
            }
            Volatile.Write(ref _computers, next);
        }
        NotifyComputersChanged();
        return saved;
    }

    private void NotifyComputersChanged() =>
        UiDispatcher.Post(() => ComputersChanged?.Invoke(this, Computers));

    private static int IndexOf(IReadOnlyList<Computer> computers, Guid id)
    {
        for (var i = 0; i < computers.Count; i++)
        {
            if (computers[i].Id == id)
            {
                return i;
            }
        }
        return -1;
    }

    private static Computer? Find(IReadOnlyList<Computer> computers, Guid id) =>
        computers.FirstOrDefault(computer => computer.Id == id);

    private static Computer? Matching(
        IReadOnlyList<Computer> computers,
        ComputerAddress address,
        RemoteProtocol remoteProtocol,
        string? username)
    {
        var candidates = computers
            .Where(computer => computer.RemoteProtocol == remoteProtocol && computer.Endpoints.Any(endpoint => endpoint.Address.Matches(address)))
            .ToList();
        if (username is null)
        {
            return candidates.FirstOrDefault();
        }
        return candidates.FirstOrDefault(computer => computer.Username == username)
               ?? candidates.FirstOrDefault(computer => string.IsNullOrEmpty(computer.Username));
    }
}
