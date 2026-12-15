using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using GoCrashFile = Io.Nekohasekai.Libsharing.CrashFile;
using GoCrashReport = Io.Nekohasekai.Libsharing.CrashReport;
using GoLibsharing = Io.Nekohasekai.Libsharing.Libsharing;

namespace Io.Nekohasekai.ScreenSharing.App;

internal static class CrashReports
{
    private const long LogLimit = 1024 * 1024;
    private const string WerModules = @"Software\Microsoft\Windows\Windows Error Reporting\RuntimeExceptionHelperModules";
    private static readonly string ModulePath = Path.Combine(AppContext.BaseDirectory, "OpenScreenSharing_wer.dll");
    private static readonly nint[] CrashFiles = GC.AllocateArray<nint>(2, pinned: true);
    private static readonly Lock LogGate = new();
    private static SafeFileHandle? _log;
    private static SafeFileHandle? _dump;
    private static string? _processFile;

    internal static string? ManagedLog { get; private set; }

    internal static void AppendLog(string message, object? exception, bool fatal)
    {
        try
        {
            lock (LogGate)
            {
                var path = fatal && ManagedLog is { } log ? log : Path.Combine(AppDirectory.Data, "crash.log");
                var file = new FileInfo(path);
                if (file.Exists && file.Length > LogLimit)
                {
                    File.Move(path, path + ".old", overwrite: true);
                }
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}\n{exception}\n\n");
            }
        }
        catch (Exception error)
        {
            Trace.TraceError($"[app] write crash log: {error.Message}");
        }
    }

    internal static unsafe void Install()
    {
        try
        {
            var root = Path.Combine(AppDirectory.Data, "crash_reports");
            var pending = Path.Combine(root, "pending");
            var processFile = Path.Combine(pending, "windows.pid");
            var nativeLog = Path.Combine(pending, "native.log");
            long crashTime = ImportApplicationError(processFile, nativeLog);
            GoLibsharing.StartCrashReports(root, $"{AppVersion.Marketing} ({AppVersion.Build})", RuntimeInformation.OSDescription, crashTime);
            ManagedLog = Path.Combine(pending, "managed.log");
            _processFile = processFile;
            try
            {
                using var process = Process.GetCurrentProcess();
                File.WriteAllText(processFile, $"{process.Id} {process.StartTime.ToFileTimeUtc()}");
            }
            catch (Exception error)
            {
                AppendLog("record crash reporter process", error, fatal: false);
            }
            const FileShare share = FileShare.ReadWrite | FileShare.Delete;
            _log = File.OpenHandle(nativeLog, FileMode.OpenOrCreate, FileAccess.Write, share);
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
            AppendLog("install crash reporter", error, fatal: false);
        }
    }

    private static long ImportApplicationError(string processFile, string nativeLog)
    {
        try
        {
            if (!File.Exists(processFile) || new FileInfo(nativeLog) is { Exists: true, Length: > 0 })
            {
                return 0;
            }
            var fields = File.ReadAllText(processFile).Split(' ');
            if (fields.Length != 2 || !int.TryParse(fields[0], out var pid) || !long.TryParse(fields[1], out var started))
            {
                return 0;
            }
            var query = new EventLogQuery("Application", PathType.LogName,
                "*[System[Provider[@Name='Application Error'] and EventID=1000] and " +
                $"EventData[Data[@Name='ProcessId']='0x{pid:x}' and Data[@Name='ProcessCreationTime']='0x{started:x}']]")
            {
                ReverseDirection = true,
            };
            using var reader = new EventLogReader(query);
            using var crash = reader.ReadEvent();
            if (crash?.TimeCreated is not { } date)
            {
                return 0;
            }
            var xml = XElement.Parse(crash.ToXml());
            var ns = xml.Name.Namespace;
            var data = xml.Element(ns + "EventData")!.Elements(ns + "Data")
                .ToDictionary(item => item.Attribute("Name")!.Value, item => item.Value);
            if (!string.Equals(data["AppPath"], Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }
            File.WriteAllText(nativeLog,
                $"Exception: 0x{data["ExceptionCode"]}\nLocation: {data["ModuleName"]}+0x{data["FaultingOffset"]}\n" +
                $"Module version: {data["ModuleVersion"]}\nSource: Windows Application Error 1000\n");
            return new DateTimeOffset(date).ToUnixTimeMilliseconds();
        }
        catch (Exception error)
        {
            AppendLog("read application error", error, fatal: false);
            return 0;
        }
    }

    internal static unsafe void Uninstall()
    {
        if (_processFile is not { } processFile)
        {
            return;
        }
        _processFile = null;
        ManagedLog = null;
        try
        {
            if (_dump != null)
            {
                fixed (nint* context = CrashFiles)
                {
                    _ = Win32.WerUnregisterRuntimeExceptionModule(ModulePath, context);
                }
                using var modules = Registry.CurrentUser.OpenSubKey(WerModules, writable: true);
                modules?.DeleteValue(ModulePath, throwOnMissingValue: false);
            }
            File.Delete(processFile);
        }
        catch (Exception error)
        {
            AppendLog("remove crash reporter", error, fatal: false);
        }
        _dump?.Dispose();
        _log?.Dispose();
        _dump = _log = null;
    }

    public static IReadOnlyList<CrashReport> List() =>
        GoLibsharing.ListCrashReports().Select(report => new CrashReport(report!)).ToArray();

    public static void DeleteAll() => GoLibsharing.DeleteAllCrashReports();
}

public sealed partial class CrashReport(GoCrashReport report)
{
    public DateTimeOffset CrashedAt { get; } = DateTimeOffset.FromUnixTimeMilliseconds(report.CrashedAt);
    public bool IsRead { get; private set; } = report.IsRead;
    public bool HasDump { get; } = report.HasDump;
    public string FileName => $"OpenScreenSharing-{report.Name}.zip";
    public IReadOnlyList<CrashReportFile> Files =>
        report.Files().Select((file, index) => new CrashReportFile(report, file, index)).ToArray();

    public void MarkRead()
    {
        report.MarkRead();
        IsRead = true;
    }

    public void Delete() => report.Delete();
    public Task ExportAsync(string path) => Task.Run(() => report.Export(path));
}

public sealed partial class CrashReportFile(GoCrashReport report, GoCrashFile file, int index)
{
    public string Name { get; } = file.Name;
    public bool IsBinary { get; } = file.IsBinary;
    public Task<string> ReadTextAsync() => Task.Run(() => report.ReadText(index));
}
