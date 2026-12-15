using System.ComponentModel;
using System.Diagnostics;

namespace Io.Nekohasekai.ScreenSharing.App;

public sealed class StorageNotice : INotifyPropertyChanged
{
    public static StorageNotice Shared { get; } = new();

    private readonly Queue<AlertState> _alerts = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private StorageNotice()
    {
    }

    public AlertState? Alert => _alerts.TryPeek(out var alert) ? alert : null;

    public void Report(string failure, Exception error)
    {
        Trace.TraceError($"[storage] {failure}: {error}");
        UiDispatcher.Post(() =>
        {
            var alert = AlertState.Failure(failure, error);
            if (_alerts.Any(existing => existing.Title == alert.Title && existing.Message == alert.Message))
            {
                return;
            }
            _alerts.Enqueue(alert);
            if (_alerts.Count == 1)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Alert)));
            }
        });
    }

    public void Dismiss()
    {
        _alerts.Dequeue();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Alert)));
    }
}
