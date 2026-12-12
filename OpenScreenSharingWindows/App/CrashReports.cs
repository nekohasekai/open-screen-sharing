using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using GoCrashReport = Io.Nekohasekai.Libsharing.CrashReport;
using GoLibsharing = Io.Nekohasekai.Libsharing.Libsharing;

namespace Io.Nekohasekai.ScreenSharing.App;

internal static class CrashReports
{
    private const string WerModules = @"Software\Microsoft\Windows\Windows Error Reporting\RuntimeExceptionHelperModules";
    private static readonly string ModulePath = Path.Combine(AppContext.BaseDirectory, "OpenScreenSharing_wer.dll");
    private static readonly nint[] CrashFiles = GC.AllocateArray<nint>(2, pinned: true);
    private static SafeFileHandle? _log;
    private static SafeFileHandle? _dump;

    internal static string? ManagedLog { get; private set; }

    internal static unsafe void Install()
    {
        try
        {
            var root = Path.Combine(AppDirectory.Data, "crash_reports");
            var version = typeof(CrashReports).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
            GoLibsharing.StartCrashReports(root, version, RuntimeInformation.OSDescription, 0);
            var pending = Path.Combine(root, "pending");
            ManagedLog = Path.Combine(pending, "managed.log");
            const FileShare share = FileShare.ReadWrite | FileShare.Delete;
            _log = File.OpenHandle(Path.Combine(pending, "native.log"), FileMode.OpenOrCreate, FileAccess.Write, share);
            _dump = File.OpenHandle(Path.Combine(pending, "native.dmp"), FileMode.OpenOrCreate, FileAccess.Write, share);
            CrashFiles[0] = _log.DangerousGetHandle();
            CrashFiles[1] = _dump.DangerousGetHandle();
            using var modules = Registry.CurrentUser.CreateSubKey(WerModules);
            modules.SetValue(ModulePath, 0, RegistryValueKind.DWord);
            fixed (nint* context = CrashFiles)
            {
                Marshal.ThrowExceptionForHR(Win32.WerRegisterRuntimeExceptionModule(ModulePath, context));
            }
        }
        catch (Exception error)
        {
            Trace.TraceError($"[app] install crash reporter: {error.Message}");
        }
    }

    internal static unsafe void Uninstall()
    {
        if (_dump is null)
        {
            return;
        }
        fixed (nint* context = CrashFiles)
        {
            _ = Win32.WerUnregisterRuntimeExceptionModule(ModulePath, context);
        }
        _dump.Dispose();
        _log!.Dispose();
        try
        {
            using var modules = Registry.CurrentUser.OpenSubKey(WerModules, writable: true);
            modules?.DeleteValue(ModulePath, throwOnMissingValue: false);
        }
        catch (Exception error)
        {
            Trace.TraceError($"[app] remove crash reporter: {error.Message}");
        }
    }

    public static IReadOnlyList<CrashReport> List()
    {
        using var list = GoLibsharing.ListCrashReports();
        return Enumerable.Range(0, list.Len()).Select(i => new CrashReport(list.Get(i))).ToArray();
    }

    public static void DeleteAll() => GoLibsharing.DeleteAllCrashReports();
}

public sealed partial class CrashReport(GoCrashReport report)
{
    public DateTimeOffset CrashedAt { get; } = DateTimeOffset.FromUnixTimeMilliseconds(report.CrashedAt);
    public bool IsRead => report.IsRead;
    public bool HasDump => report.HasDump;
    public string FileName => $"OpenScreenSharing-{report.Name}.zip";
    public IReadOnlyList<CrashReportFile> Files =>
        Enumerable.Range(0, report.FileCount()).Select(i => new CrashReportFile(report, i)).ToArray();

    public void MarkRead() => report.MarkRead();
    public void Delete() => report.Delete();
    public Task ExportAsync(string path) => Task.Run(() => report.Export(path));
}

public sealed partial class CrashReportFile(GoCrashReport report, int index)
{
    public string Name { get; } = report.FileName(index);
    public bool IsBinary { get; } = report.FileIsBinary(index);
    public Task<string> ReadTextAsync() => Task.Run(() => report.ReadText(index));
}
