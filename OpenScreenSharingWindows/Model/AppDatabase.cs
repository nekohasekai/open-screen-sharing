using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.Data.Sqlite;

namespace Io.Nekohasekai.ScreenSharing.Model;

public sealed class AppDatabase
{
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    private static readonly TimeSpan CheckpointInterval = TimeSpan.FromSeconds(30);

    private static readonly (string Name, string Type, Func<Computer, object?> Value)[] ComputerColumns =
    [
        ("id", "TEXT PRIMARY KEY NOT NULL", computer => computer.Id.ToString("D")),
        ("name", "TEXT NOT NULL", computer => computer.Name),
        ("host", "TEXT NOT NULL", computer => computer.Host),
        ("port", "INTEGER NOT NULL", computer => computer.Port),
        ("username", "TEXT NOT NULL", computer => computer.Username),
        ("password", "BLOB", computer => computer switch
        {
            { Authenticates: false } => null,
            { UndecryptablePassword: { } stored, Password: "" } when stored.Username == computer.Username => stored.Data,
            _ => CredentialProtection.Protect(computer.Password),
        }),
        ("authenticates", "INTEGER NOT NULL", computer => computer.Authenticates),
        ("model", "TEXT NOT NULL", computer => computer.Model),
        ("enclosureColor", "TEXT NOT NULL", computer => computer.EnclosureColor),
        ("lastConnected", "INTEGER", computer => computer.LastConnected?.ToUnixTimeMilliseconds()),
        ("thumbnail", "BLOB", computer => computer.Thumbnail),
        ("createdAt", "INTEGER NOT NULL", computer => computer.CreatedAt.ToUnixTimeMilliseconds()),
        ("usesHighPerformance", "INTEGER NOT NULL", computer => computer.UsesHighPerformance),
        ("networkQuality", "TEXT NOT NULL", computer => computer.NetworkQuality.RawValue()),
        ("internetHighDefinition", "INTEGER NOT NULL", computer => computer.InternetHighDefinition),
        ("internetBandwidthMbps", "INTEGER NOT NULL", computer => computer.InternetBandwidthMbps),
        ("additionalEndpoints", "TEXT NOT NULL", computer => JsonSerializer.Serialize(computer.AdditionalEndpoints, ModelJsonContext.Default.IReadOnlyListStoredEndpoint)),
        ("remoteProtocol", "TEXT NOT NULL", computer => computer.RemoteProtocol.RawValue()),
        ("trustedFingerprint", "TEXT NOT NULL", computer => computer.TrustedFingerprint),
        ("keepsAlive", "INTEGER NOT NULL", computer => computer.KeepsAlive),
        ("disablesUDP", "INTEGER NOT NULL", computer => computer.DisablesUDP),
        ("reversesScrolling", "INTEGER NOT NULL", computer => computer.ReversesScrolling),
        ("quality", "TEXT NOT NULL", computer => computer.Quality.RawValue()),
        ("observes", "INTEGER NOT NULL", computer => computer.Observes),
        ("sharesClipboard", "INTEGER NOT NULL", computer => computer.SharesClipboard),
        ("resolutionScale", "REAL NOT NULL", computer => computer.ResolutionScale),
        ("displayID", "INTEGER NOT NULL", computer => computer.DisplayID),
        ("usesHDR", "INTEGER NOT NULL", computer => computer.UsesHDR),
        ("receivesAudio", "INTEGER NOT NULL", computer => computer.ReceivesAudio),
        ("sendsAudio", "INTEGER NOT NULL", computer => computer.SendsAudio),
        ("keyboardSources", "TEXT NOT NULL", computer => JsonSerializer.Serialize(computer.KeyboardSources, ModelJsonContext.Default.IReadOnlyListString)),
        ("windowWidth", "REAL NOT NULL", computer => computer.WindowWidth),
        ("windowHeight", "REAL NOT NULL", computer => computer.WindowHeight),
        ("locksPointer", "INTEGER NOT NULL", computer => computer.LocksPointer),
        ("usesNativeTouch", "INTEGER NOT NULL", computer => computer.UsesNativeTouch),
    ];

    private static readonly string Columns = string.Join(", ", ComputerColumns.Select(column => column.Name));

    private static readonly string SaveComputerSql =
        $"INSERT OR REPLACE INTO computers ({Columns}) VALUES ({string.Join(", ", ComputerColumns.Select(column => "$" + column.Name))});";

    public static AppDatabase Shared { get; } = Open();

    private readonly SqliteConnection _connection;
    private readonly Lock _gate = new();
    private long _lastCheckpoint = Stopwatch.GetTimestamp();

    private AppDatabase(SqliteConnection connection)
    {
        _connection = connection;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            lock (_gate)
            {
                Checkpoint(always: true);
            }
        };
    }

    private static AppDatabase Open()
    {
        try
        {
            var path = Path.Combine(AppDirectory.Data, "Screen Sharing.sqlite");
            try
            {
                return new AppDatabase(Connect(path));
            }
            catch (SqliteException error) when (error.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
            {
                Trace.TraceError($"[storage] reset {Path.GetFileName(path)}: {error}");
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                {
                    File.Delete(path + suffix);
                }
                return new AppDatabase(Connect(path));
            }
        }
        catch (Exception error)
        {
            StorageNotice.Shared.Report(L.Tr("Load Failed"), error);
            return new AppDatabase(Connect(":memory:"));
        }
    }

    private static SqliteConnection Connect(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            Execute(connection, $"""
                PRAGMA journal_mode = WAL;
                CREATE TABLE IF NOT EXISTS computers ({string.Join(", ", ComputerColumns.Select(column => $"{column.Name} {column.Type}"))});
                CREATE TABLE IF NOT EXISTS preferences (
                    name TEXT PRIMARY KEY NOT NULL,
                    data BLOB NOT NULL
                );
                """);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void Checkpoint(bool always)
    {
        if (!always && Stopwatch.GetElapsedTime(_lastCheckpoint) < CheckpointInterval)
        {
            return;
        }
        _lastCheckpoint = Stopwatch.GetTimestamp();
        try
        {
            Execute(_connection, "PRAGMA wal_checkpoint(PASSIVE);");
        }
        catch (Exception error) when (error is SqliteException or InvalidOperationException)
        {
            Trace.TraceError($"[storage] checkpoint: {error}");
        }
    }

    public T Read<T>(Func<DatabaseSession, T> action)
    {
        lock (_gate)
        {
            return action(new DatabaseSession(_connection, null));
        }
    }

    public void Write(Action<DatabaseSession> action)
    {
        lock (_gate)
        {
            using (var transaction = _connection.BeginTransaction())
            {
                action(new DatabaseSession(_connection, transaction));
                transaction.Commit();
            }
            Checkpoint(always: false);
        }
    }

    public readonly struct DatabaseSession
    {
        private static readonly HashSet<string> ReportedRows = [];
        private static readonly HashSet<Guid> UndecryptablePasswords = [];

        private readonly SqliteConnection _connection;
        private readonly SqliteTransaction? _transaction;

        internal DatabaseSession(SqliteConnection connection, SqliteTransaction? transaction)
        {
            _connection = connection;
            _transaction = transaction;
        }

        private SqliteCommand Command(string sql)
        {
            var command = _connection.CreateCommand();
            command.Transaction = _transaction;
            command.CommandText = sql;
            return command;
        }

        public List<Computer> FetchAllComputers()
        {
            using var command = Command($"SELECT {Columns} FROM computers ORDER BY createdAt;");
            using var reader = command.ExecuteReader();
            var computers = new List<Computer>();
            while (reader.Read())
            {
                if (ReadComputer(reader) is { } computer)
                {
                    computers.Add(computer);
                }
            }
            return computers;
        }

        public Computer? FetchComputer(Guid id)
        {
            using var command = Command($"SELECT {Columns} FROM computers WHERE id = $id;");
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            using var reader = command.ExecuteReader();
            return reader.Read() ? ReadComputer(reader) : null;
        }

        public void SaveComputer(Computer computer)
        {
            using var command = Command(SaveComputerSql);
            foreach (var (name, _, value) in ComputerColumns)
            {
                command.Parameters.AddWithValue("$" + name, value(computer) ?? DBNull.Value);
            }
            command.ExecuteNonQuery();
        }

        public void DeleteComputer(Guid id)
        {
            using var command = Command("DELETE FROM computers WHERE id = $id;");
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.ExecuteNonQuery();
        }

        public byte[]? GetPreference(string name)
        {
            using var command = Command("SELECT data FROM preferences WHERE name = $name;");
            command.Parameters.AddWithValue("$name", name);
            using var reader = command.ExecuteReader();
            return reader.Read() ? reader.GetFieldValue<byte[]>(0) : null;
        }

        public void SavePreference(string name, byte[] data)
        {
            using var command = Command("INSERT OR REPLACE INTO preferences (name, data) VALUES ($name, $data);");
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.Add("$data", SqliteType.Blob).Value = data;
            command.ExecuteNonQuery();
        }

        public void DeletePreference(string name)
        {
            using var command = Command("DELETE FROM preferences WHERE name = $name;");
            command.Parameters.AddWithValue("$name", name);
            command.ExecuteNonQuery();
        }

        private static Computer? ReadComputer(SqliteDataReader reader)
        {
            string Text(string name) => reader.GetString(reader.GetOrdinal(name));
            bool Flag(string name) => reader.GetBoolean(reader.GetOrdinal(name));
            int Integer(string name) => reader.GetInt32(reader.GetOrdinal(name));
            double Real(string name) => reader.GetDouble(reader.GetOrdinal(name));
            byte[]? Blob(string name) =>
                reader.IsDBNull(reader.GetOrdinal(name)) ? null : reader.GetFieldValue<byte[]>(reader.GetOrdinal(name));

            try
            {
                var id = Guid.Parse(Text("id"));
                var username = Text("username");
                var authenticates = Flag("authenticates");
                var password = "";
                UndecryptablePassword? undecryptable = null;
                if (authenticates && Blob("password") is { } data)
                {
                    try
                    {
                        password = CredentialProtection.Unprotect(data);
                    }
                    catch (Win32Exception error)
                    {
                        if (UndecryptablePasswords.Add(id))
                        {
                            Trace.TraceWarning($"[storage] cannot decrypt password of {id}: {error.Message}");
                        }
                        undecryptable = new UndecryptablePassword(username, data);
                    }
                }
                var lastConnected = reader.GetOrdinal("lastConnected");
                return new Computer
                {
                    Id = id,
                    Name = Text("name"),
                    Host = Text("host"),
                    Port = Integer("port"),
                    Username = username,
                    Password = password,
                    Authenticates = authenticates,
                    UndecryptablePassword = undecryptable,
                    Model = Text("model"),
                    EnclosureColor = Text("enclosureColor"),
                    LastConnected = reader.IsDBNull(lastConnected) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(lastConnected)),
                    Thumbnail = Blob("thumbnail"),
                    CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(reader.GetOrdinal("createdAt"))),
                    UsesHighPerformance = Flag("usesHighPerformance"),
                    NetworkQuality = CamelCaseEnum.Parse<NetworkQuality>(Text("networkQuality")) ?? NetworkQuality.LocalNetwork,
                    InternetHighDefinition = Flag("internetHighDefinition"),
                    InternetBandwidthMbps = Integer("internetBandwidthMbps"),
                    AdditionalEndpoints = JsonSerializer.Deserialize(Text("additionalEndpoints"), ModelJsonContext.Default.IReadOnlyListStoredEndpoint) ?? [],
                    RemoteProtocol = CamelCaseEnum.Parse<RemoteProtocol>(Text("remoteProtocol")) ?? RemoteProtocol.Vnc,
                    TrustedFingerprint = Text("trustedFingerprint"),
                    KeepsAlive = Flag("keepsAlive"),
                    DisablesUDP = Flag("disablesUDP"),
                    ReversesScrolling = Flag("reversesScrolling"),
                    Quality = CamelCaseEnum.Parse<SessionQuality>(Text("quality")) ?? SessionQuality.Adaptive,
                    Observes = Flag("observes"),
                    SharesClipboard = Flag("sharesClipboard"),
                    ResolutionScale = Real("resolutionScale"),
                    DisplayID = reader.GetInt64(reader.GetOrdinal("displayID")),
                    UsesHDR = Flag("usesHDR"),
                    ReceivesAudio = Flag("receivesAudio"),
                    SendsAudio = Flag("sendsAudio"),
                    KeyboardSources = JsonSerializer.Deserialize(Text("keyboardSources"), ModelJsonContext.Default.IReadOnlyListString) ?? [],
                    WindowWidth = Real("windowWidth"),
                    WindowHeight = Real("windowHeight"),
                    LocksPointer = Flag("locksPointer"),
                    UsesNativeTouch = Flag("usesNativeTouch"),
                };
            }
            catch (Exception error) when (error is not SqliteException)
            {
                if (ReportedRows.Add(Convert.ToString(reader.GetValue(reader.GetOrdinal("id"))) ?? ""))
                {
                    StorageNotice.Shared.Report(L.Tr("Load Failed"), error);
                }
                return null;
            }
        }
    }
}
