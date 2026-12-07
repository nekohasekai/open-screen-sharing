using Microsoft.UI.Dispatching;

namespace Io.Nekohasekai.ScreenSharing.App;

public static class UiDispatcher
{
    private static DispatcherQueue? _queue;

    public static void CaptureCurrentThread()
    {
        _queue = DispatcherQueue.GetForCurrentThread();
    }

    public static bool HasThreadAccess => _queue is { } queue && queue.HasThreadAccess;

    public static void Post(Action action)
    {
        if (_queue is not { } queue)
        {
            action();
            return;
        }
        queue.TryEnqueue(action.Invoke);
    }

    public static void Run(Action action)
    {
        if (_queue is not { } queue || queue.HasThreadAccess)
        {
            action();
            return;
        }
        queue.TryEnqueue(action.Invoke);
    }
}
