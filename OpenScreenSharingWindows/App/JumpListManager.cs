using System.Diagnostics;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.App;

public static unsafe class JumpListManager
{
    private const string AppUserModelId = "Io.Nekohasekai.ScreenSharing";

    private const ushort VtLpwstr = 31;
    private static readonly TimeSpan UpdateDelay = TimeSpan.FromSeconds(1);

    private static readonly Guid ClsidDestinationList = new("77f10cf0-3db5-4966-b520-b7c54fd35ed6");
    private static readonly Guid ClsidEnumerableObjectCollection = new("2d3468c1-36a7-43b6-ac24-d3f02fd9607a");
    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-c000-000000000046");
    private static readonly Guid IidObjectArray = new("92ca9dcd-5622-4bba-a805-5e9f541bd8c9");
    private static readonly Guid IidShellLinkW = new("000214f9-0000-0000-c000-000000000046");
    private static readonly PropertyKey TitleKey = new(new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), 2);

    private static readonly Timer UpdateTimer = new(_ => Commit(), null, Timeout.Infinite, Timeout.Infinite);
    private static readonly Lock StateGate = new();
    private static readonly HashSet<string> RemovedArguments = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<Guid> _openComputers = [];
    private static JumpListRequest? _committed;
    private static JumpListRequest? _pending;
    private static bool _workerRunning;

    private sealed record JumpListEntry(Guid Id, string Title);

    private sealed record JumpListRequest(JumpListEntry[] Entries, string ConnectionsTitle)
    {
        public bool Matches(JumpListRequest other) =>
            ConnectionsTitle == other.ConnectionsTitle &&
            Entries.SequenceEqual(other.Entries);
    }

    public static void InitializeAppUserModelId()
    {
        Marshal.ThrowExceptionForHR(Win32.SetCurrentProcessExplicitAppUserModelID(AppUserModelId));
    }

    public static void Start()
    {
        ComputerStore.Shared.ComputersChanged += (_, _) => Schedule();
        AppSettings.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.ComputerOrder))
            {
                Schedule();
            }
        };
        Schedule();
    }

    public static void SetOpenComputers(IEnumerable<Guid> computerIds)
    {
        var next = computerIds.ToHashSet();
        if (_openComputers.SetEquals(next))
        {
            return;
        }
        _openComputers = next;
        Schedule();
    }

    private static void Schedule()
    {
        var entries = ComputerStore.Shared.OrderedComputers
            .Where(computer => !_openComputers.Contains(computer.Id))
            .Select(computer => new JumpListEntry(computer.Id, computer.DisplayName))
            .ToArray();
        var request = new JumpListRequest(entries, L.Tr("Connections"));
        lock (StateGate)
        {
            if (_pending is null && !_workerRunning && _committed is { } committed && committed.Matches(request))
            {
                return;
            }
            _pending = request;
        }
        UpdateTimer.Change(UpdateDelay, Timeout.InfiniteTimeSpan);
    }

    private static void Commit()
    {
        lock (StateGate)
        {
            if (_pending is null || _workerRunning)
            {
                return;
            }
            _workerRunning = true;
        }
        var thread = new Thread(RunWorker)
        {
            IsBackground = true,
            Name = "JumpListUpdater",
        };
        thread.SetApartmentState(ApartmentState.STA);
        try
        {
            thread.Start();
        }
        catch
        {
            lock (StateGate)
            {
                _workerRunning = false;
            }
            throw;
        }
    }

    private static void RunWorker()
    {
        while (true)
        {
            JumpListRequest request;
            lock (StateGate)
            {
                if (_pending is not { } next)
                {
                    _workerRunning = false;
                    return;
                }
                _pending = null;
                if (_committed is { } committed && committed.Matches(next))
                {
                    continue;
                }
                request = next;
            }

            try
            {
                Update(request.Entries, request.ConnectionsTitle);
                lock (StateGate)
                {
                    _committed = request;
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning($"[jumplist] update jump list: {error.Message}");
            }
        }
    }

    private static void Update(JumpListEntry[] entries, string connectionsTitle)
    {
        var executable = Environment.ProcessPath!;
        var destinations = Win32.CreateComObject<ICustomDestinationList>(ClsidDestinationList);
        destinations.SetAppID(AppUserModelId);
        destinations.BeginList(out var minSlots, IidObjectArray, out var removedPointer);
        var removed = Win32.WrapComObject<IObjectArray>(removedPointer);
        var buffer = stackalloc char[1024];
        for (uint index = 0, count = removed.GetCount(); index < count; index++)
        {
            var link = Win32.WrapComObject<IShellLinkW>(removed.GetAt(index, IidShellLinkW));
            link.GetArguments(buffer, 1024);
            RemovedArguments.Add(new string(buffer));
        }

        var visible = entries
            .Select(entry => (Entry: entry, Arguments: $"{LaunchActivation.ConnectArgument} {entry.Id:D}"))
            .Where(item => !RemovedArguments.Contains(item.Arguments))
            .Take((int)minSlots)
            .ToArray();
        if (visible.Length > 0)
        {
            var recent = Win32.CreateComObject<IObjectCollection>(ClsidEnumerableObjectCollection);
            foreach (var (entry, arguments) in visible)
            {
                recent.AddObject(CreateShellLink(executable, arguments, entry.Title));
            }
            try
            {
                destinations.AppendCategory(connectionsTitle, recent);
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        destinations.CommitList();
    }

    private static IShellLinkW CreateShellLink(string executable, string arguments, string title)
    {
        var link = Win32.CreateComObject<IShellLinkW>(ClsidShellLink);
        link.SetPath(executable);
        link.SetArguments(arguments);
        link.SetIconLocation(executable, 0);
        var titleText = Marshal.StringToCoTaskMemUni(title);
        try
        {
            var properties = (IPropertyStore)link;
            var value = new PropVariant { Type = VtLpwstr, Pointer = titleText };
            properties.SetValue(TitleKey, value);
            properties.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(titleText);
        }
        return link;
    }
}
