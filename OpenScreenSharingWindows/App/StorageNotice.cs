using System.ComponentModel;
using System.Diagnostics;

namespace Io.Nekohasekai.ScreenSharing.App;

public sealed class StorageNotice : INotifyPropertyChanged
{
    public static StorageNotice Shared { get; } = new();

    private readonly Queue<AlertState> _queued = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private StorageNotice()
    {
    }

    public AlertState? Alert { get; private set; }

    public void Report(string failure, Exception error)
    {
        Trace.TraceError($"[storage] {failure}: {error}");
        UiDispatcher.Post(() =>
        {
            var alert = AlertState.Failure(failure, error);
            if ((Alert is not null && Alert.Title == alert.Title && Alert.Message == alert.Message) ||
                _queued.Any(existing => existing.Title == alert.Title && existing.Message == alert.Message))
            {
                return;
            }
            if (Alert is not null)
            {
                _queued.Enqueue(alert);
                return;
            }
            Alert = alert;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Alert)));
        });
    }

    public void Dismiss()
    {
        Alert = null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Alert)));
        if (_queued.Count == 0)
        {
            return;
        }
        UiDispatcher.Post(() =>
        {
            if (Alert is not null || !_queued.TryDequeue(out var next))
            {
                return;
            }
            Alert = next;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Alert)));
        });
    }
}
