using System.Diagnostics;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Io.Nekohasekai.ScreenSharing.SessionUI;
using Io.Nekohasekai.ScreenSharing.Update;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Io.Nekohasekai.ScreenSharing;

public partial class ScreenSharingApp : Application
{
    private const int LayoutCycleError = unchecked((int)0x802B0014);

    private readonly LaunchActivation? _initialActivation;

    public ScreenSharingApp(LaunchActivation? initialActivation)
    {
        _initialActivation = initialActivation;
        UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        InitializeComponent();
    }

    public static new ScreenSharingApp Current => (ScreenSharingApp)Application.Current;

    public MainWindow? MainWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        DecoderCapabilities.Prepare();
        _ = AppDatabase.Shared;
        _ = Task.Run(AppDirectory.CleanTemporaryTransfers);
        JumpListManager.Start();

        var mainWindow = EnsureMainWindow();
        mainWindow.Activate();
        if (_initialActivation is not null)
        {
            mainWindow.RunWhenLoaded(() => HandleActivation(_initialActivation, bringToFront: false));
        }

        UpdateManager.Shared.CheckOnLaunch();
    }

    public MainWindow ShowMainWindow()
    {
        var window = EnsureMainWindow();
        window.BringToFront();
        return window;
    }

    internal void HandleActivation(LaunchActivation? activation, bool bringToFront)
    {
        if (activation is LaunchActivation.Connect connect)
        {
            if (ComputerStore.Shared.Computer(connect.ComputerId) is { } computer)
            {
                SessionWindowManager.OpenSession(new SessionLaunchRequest(computer));
            }
            return;
        }

        var window = bringToFront ? ShowMainWindow() : EnsureMainWindow();
        if (activation is LaunchActivation.OpenLink openLink)
        {
            window.OpenRemoteLink(openLink.Link);
        }
    }

    public void Relaunch()
    {
        CrashReports.Uninstall();
        AppInstance.GetCurrent().UnregisterKey();
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose();
        }
        catch
        {
            if (AppInstance.FindOrRegisterForKey(Program.InstanceKey).IsCurrent)
            {
                CrashReports.Install();
            }
            throw;
        }
        ExitApplication();
    }

    public void ExitApplication()
    {
        try
        {
            CrashReports.Uninstall();
            AppInstance.GetCurrent().UnregisterKey();
            SessionWindowManager.CloseAll();
            MainWindow?.Close();
            Exit();
        }
        catch
        {
            Environment.Exit(0);
        }
    }

    private MainWindow EnsureMainWindow()
    {
        if (MainWindow is { } existing)
        {
            return existing;
        }
        var window = new MainWindow();
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(MainWindow, window))
            {
                MainWindow = null;
            }
        };
        MainWindow = window;
        return window;
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        e.Handled = e.Exception?.HResult != LayoutCycleError;
        Program.AppendCrashLog(e.Message, e.Exception, fatal: !e.Handled);
        Trace.TraceError($"[app] unhandled exception: {e.Message} {e.Exception}");
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Trace.TraceError($"[app] unobserved task exception: {e.Exception}");
        e.SetObserved();
    }
}
