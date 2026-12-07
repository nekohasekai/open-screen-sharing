using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Update;

public enum UpdatePhase
{
    Idle,
    Downloading,
    Installing,
}

public sealed class UpdateManager : INotifyPropertyChanged
{
    private const string ChecksAutomaticallyKey = "checksForUpdatesAutomatically";
    private const string GitHubTokenKey = "githubToken";
    private const string TrackKey = "updateTrack";
    private const string PresentedBuildKey = "presentedUpdateBuild";
    private const int ErrorCancelled = 1223;

    private static readonly Guid DownloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");

    public static UpdateManager Shared { get; } = new();

    private readonly PreferenceStore _store = PreferenceStore.Shared;
    private bool _checksAutomatically;
    private string _githubToken;
    private UpdateTrack _track;
    private bool _isChecking;
    private UpdatePhase _phase = UpdatePhase.Idle;
    private double _progress;
    private AvailableUpdate? _presented;
    private AlertState? _alert;

    public event PropertyChangedEventHandler? PropertyChanged;

    private UpdateManager()
    {
        _checksAutomatically = _store.Value(ChecksAutomaticallyKey, ModelJsonContext.Default.NullableBoolean) ?? false;
        _githubToken = _store.ProtectedString(GitHubTokenKey) ?? "";
        _track = _store.Value(TrackKey, UpdateJsonContext.Default.NullableUpdateTrack) ?? UpdateTrack.Stable;
    }

    public bool ChecksAutomatically
    {
        get => _checksAutomatically;
        set
        {
            if (_checksAutomatically == value && _store.Contains(ChecksAutomaticallyKey))
            {
                return;
            }
            _checksAutomatically = value;
            _store.Set(ChecksAutomaticallyKey, value, ModelJsonContext.Default.Boolean);
            NotifyChanged();
        }
    }

    public string GitHubToken
    {
        get => _githubToken;
        set
        {
            if (_githubToken == value)
            {
                return;
            }
            _githubToken = value;
            if (value.Length == 0)
            {
                _store.Remove(GitHubTokenKey);
            }
            else
            {
                _store.SetProtectedString(GitHubTokenKey, value);
            }
            NotifyChanged();
        }
    }

    public UpdateTrack Track
    {
        get => _track;
        set
        {
            if (_track == value)
            {
                return;
            }
            _track = value;
            _store.Set(TrackKey, value, UpdateJsonContext.Default.UpdateTrack);
            NotifyChanged();
        }
    }

    public bool IsChecking
    {
        get => _isChecking;
        private set => SetField(ref _isChecking, value);
    }

    public UpdatePhase Phase
    {
        get => _phase;
        private set => SetField(ref _phase, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetField(ref _progress, value);
    }

    public AvailableUpdate? Presented
    {
        get => _presented;
        set => SetField(ref _presented, value);
    }

    public AlertState? Alert
    {
        get => _alert;
        set => SetField(ref _alert, value);
    }

    public void CheckOnLaunch()
    {
        if (!_store.Contains(ChecksAutomaticallyKey))
        {
            Alert = new AlertState(
                Title: L.Tr("Check for Updates Automatically?"),
                Actions:
                [
                    new AlertAction(L.Tr("Don’t Check"), AlertRole.Cancel, Perform: () => ChecksAutomatically = false),
                    new AlertAction(L.Tr("Check Automatically"), IsDefault: true, Perform: () =>
                    {
                        ChecksAutomatically = true;
                        _ = CheckAsync(manually: false);
                    }),
                ]);
        }
        else if (ChecksAutomatically)
        {
            _ = CheckAsync(manually: false);
        }
    }

    public async Task CheckAsync(bool manually)
    {
        if (IsChecking)
        {
            return;
        }
        IsChecking = true;
        try
        {
            AvailableUpdate? update;
            try
            {
                update = await UpdateChecker.CheckAsync(Track, GitHubToken);
            }
            catch (Exception error)
            {
                Trace.TraceError($"[update] check for updates: {error}");
                if (manually)
                {
                    Alert = AlertState.Failure(L.Tr("Update Check Failed"), error);
                }
                return;
            }

            if (update is null)
            {
                if (manually)
                {
                    Alert = new AlertState(L.Tr("You’re Up to Date"));
                }
                return;
            }
            if (manually || _store.Value(PresentedBuildKey, ModelJsonContext.Default.NullableInt32) != update.Build)
            {
                _store.Set(PresentedBuildKey, update.Build, ModelJsonContext.Default.NullableInt32);
                Presented = update;
            }
        }
        finally
        {
            IsChecking = false;
        }
    }

    public async Task<bool> InstallAsync(AvailableUpdate update)
    {
        if (Phase != UpdatePhase.Idle)
        {
            return false;
        }
        Phase = UpdatePhase.Downloading;
        Progress = 0;
        try
        {
            var package = await UpdateChecker.DownloadAsync(
                update,
                GitHubToken,
                progress => UiDispatcher.Post(() =>
                {
                    if (Phase == UpdatePhase.Downloading)
                    {
                        Progress = progress;
                    }
                }));
            Phase = UpdatePhase.Installing;
            var scope = Installation.Scope;
            await Task.Run(() =>
            {
                switch (scope)
                {
                    case InstallationScope.Portable:
                        RevealInDownloads(package);
                        break;
                    case InstallationScope.CurrentUser:
                        var startInfo = new ProcessStartInfo(package, "/S /CurrentUser /Relaunch")
                        {
                            UseShellExecute = false,
                        };
                        startInfo.Environment["__COMPAT_LAYER"] = "RunAsInvoker";
                        Process.Start(startInfo)!.Dispose();
                        break;
                    case InstallationScope.AllUsers:
                        Process.Start(new ProcessStartInfo(package, "/S /AllUsers /Relaunch")
                        {
                            UseShellExecute = true,
                            Verb = "runas",
                        })!.Dispose();
                        break;
                }
            });
            if (scope == InstallationScope.Portable)
            {
                Phase = UpdatePhase.Idle;
                return true;
            }
        }
        catch (Win32Exception error) when (error.NativeErrorCode == ErrorCancelled)
        {
            Phase = UpdatePhase.Idle;
            return false;
        }
        catch (Exception error)
        {
            Trace.TraceError($"[update] install update: {error}");
            Phase = UpdatePhase.Idle;
            Alert = AlertState.Failure(L.Tr("Update Failed"), error);
            return false;
        }
        UiDispatcher.Post(ScreenSharingApp.Current.ExitApplication);
        return true;
    }

    private static unsafe void RevealInDownloads(string package)
    {
        Marshal.ThrowExceptionForHR(Win32.SHGetKnownFolderPath(DownloadsFolder, 0, 0, out var folder));
        string downloads;
        try
        {
            downloads = new string(folder);
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)folder);
        }
        var destination = Path.Combine(downloads, Path.GetFileName(package));
        File.Copy(package, destination, overwrite: true);
        Process.Start("explorer.exe", $"/select,\"{destination}\"").Dispose();
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }
        field = value;
        NotifyChanged(propertyName);
    }

    private void NotifyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
