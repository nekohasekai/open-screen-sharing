using System.Diagnostics;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Io.Nekohasekai.ScreenSharing;

public static class Program
{
    internal const string InstanceKey = "Io.Nekohasekai.ScreenSharing";
    private const uint CoWaitDefault = 0;

    private static Exception? _loggedException;

    private static readonly Lock ActivationGate = new();
    private static List<LaunchActivation?>? _pendingActivations = [];
    private static ScreenSharingApp? _app;

    [STAThread]
    public static void Main()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (!ReferenceEquals(e.ExceptionObject, _loggedException))
            {
                CrashReports.AppendLog("unhandled exception", e.ExceptionObject, fatal: true);
            }
        };
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            var instance = AppInstance.FindOrRegisterForKey(InstanceKey);
            if (!instance.IsCurrent)
            {
                Redirect(instance);
                return;
            }
            instance.Activated += OnActivated;

            CrashReports.Install();
            LibsharingLog.Install();
            JumpListManager.InitializeAppUserModelId();
            AppLanguage.Initialize();
            var initialActivation = LaunchActivation.From(AppInstance.GetCurrent().GetActivatedEventArgs());

            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                UiDispatcher.CaptureCurrentThread();
                FocusActivationGuard.InstallOnCurrentThread();
                var app = new ScreenSharingApp(initialActivation);
                List<LaunchActivation?> pending;
                lock (ActivationGate)
                {
                    _app = app;
                    pending = _pendingActivations!;
                    _pendingActivations = null;
                }
                foreach (var activation in pending)
                {
                    UiDispatcher.Post(() => app.HandleActivation(activation, bringToFront: true));
                }
            });
            CrashReports.Uninstall();
        }
        catch (Exception ex)
        {
            CrashReports.AppendLog("startup failed", ex, fatal: true);
            _loggedException = ex;
            throw;
        }
    }

    private static unsafe void Redirect(AppInstance instance)
    {
        _ = Win32.AllowSetForegroundWindow(instance.ProcessId);
        var arguments = AppInstance.GetCurrent().GetActivatedEventArgs();
        using var redirected = new ManualResetEvent(false);
        Exception? error = null;
        _ = Task.Run(() =>
        {
            try
            {
                instance.RedirectActivationToAsync(arguments).AsTask().Wait();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                redirected.Set();
            }
        });
        var handle = redirected.SafeWaitHandle.DangerousGetHandle();
        _ = Win32.CoWaitForMultipleObjects(CoWaitDefault, Win32.Infinite, 1, &handle, out _);
        if (error is not null)
        {
            Trace.TraceWarning($"[app] redirect activation: {error.Message}");
        }
    }

    private static void OnActivated(object? sender, AppActivationArguments arguments)
    {
        var activation = LaunchActivation.From(arguments);
        ScreenSharingApp app;
        lock (ActivationGate)
        {
            if (_app is null)
            {
                _pendingActivations!.Add(activation);
                return;
            }
            app = _app;
        }
        UiDispatcher.Post(() => app.HandleActivation(activation, bringToFront: true));
    }
}
