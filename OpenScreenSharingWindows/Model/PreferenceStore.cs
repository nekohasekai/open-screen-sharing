using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

public sealed class PreferenceStore
{
    public static PreferenceStore Shared { get; } = new();

    private PreferenceStore()
    {
    }

    public bool Contains(string name) => Load(name) is not null;

    public T? Value<T>(string name, JsonTypeInfo<T> typeInfo)
    {
        if (Load(name) is not { } data)
        {
            return default;
        }
        try
        {
            return JsonSerializer.Deserialize(data, typeInfo);
        }
        catch (JsonException error)
        {
            Trace.TraceError($"[storage] read preference {name}: {error}");
            return default;
        }
    }

    public void Set<T>(string name, T value, JsonTypeInfo<T> typeInfo) =>
        Save(name, JsonSerializer.SerializeToUtf8Bytes(value, typeInfo));

    public string? ProtectedString(string name)
    {
        if (Load(name) is not { } data)
        {
            return null;
        }
        try
        {
            return CredentialProtection.Unprotect(data);
        }
        catch (Win32Exception error)
        {
            Trace.TraceWarning($"[storage] cannot decrypt preference {name}: {error.Message}");
            return null;
        }
    }

    public void SetProtectedString(string name, string value) =>
        Save(name, CredentialProtection.Protect(value));

    public void Remove(string name)
    {
        try
        {
            AppDatabase.Shared.Write(session => session.DeletePreference(name));
        }
        catch (Exception error)
        {
            StorageNotice.Shared.Report(L.Tr("Save Failed"), error);
        }
    }

    private static byte[]? Load(string name)
    {
        try
        {
            return AppDatabase.Shared.Read(session => session.GetPreference(name));
        }
        catch (Exception error)
        {
            StorageNotice.Shared.Report(L.Tr("Load Failed"), error);
            return null;
        }
    }

    private static void Save(string name, byte[] data)
    {
        try
        {
            AppDatabase.Shared.Write(session => session.SavePreference(name, data));
        }
        catch (Exception error)
        {
            StorageNotice.Shared.Report(L.Tr("Save Failed"), error);
        }
    }
}
