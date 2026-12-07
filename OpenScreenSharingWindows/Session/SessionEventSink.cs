using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Vortice.Direct3D11;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

internal sealed class SessionEventSink
{
    private readonly Lock _gate = new();
    private readonly SessionController _controller;
    private readonly DisplayPipeline _pipeline;
    private readonly VideoDecoder _decoder;

    private bool _detached;
    private AudioPlayer? _audioPlayer;
    private bool _isVideo;

    public SessionEventSink(SessionController controller, ID3D11Device? device)
    {
        _controller = controller;
        _pipeline = controller.Pipeline;
        _decoder = new VideoDecoder(
            output: DecodedVideo,
            requestKeyframe: () => Session?.RequestKeyframe(),
            unsupported: (hdr, error) => Post(() => _controller.VideoDecodingFailed(error, hdr)),
            device: device);
    }

    public LibsharingSession? Session { get; set; }

    private bool IsDetached
    {
        get
        {
            lock (_gate)
            {
                return _detached;
            }
        }
    }

    public void SetD3D11Device(ID3D11Device? device)
    {
        lock (_gate)
        {
            if (!_detached)
            {
                _decoder.SetDevice(device);
            }
        }
    }

    public void Detach()
    {
        AudioPlayer? player;
        lock (_gate)
        {
            _detached = true;
            player = _audioPlayer;
            _audioPlayer = null;
        }
        player?.Dispose();
        _decoder.Dispose();
    }

    private void Post(Action action)
    {
        UiDispatcher.Post(() =>
        {
            if (!IsDetached)
            {
                action();
            }
        });
    }

    private void PictureReady(int picture, double arrival, double? capture, double? composed)
    {
        var debugInfo = _controller.DebugInfo;
        if (debugInfo.IsRunning)
        {
            debugInfo.PictureReady(picture, arrival, capture, composed);
        }
    }

    public void PhaseChanged(SessionPhase phase) =>
        Post(() => _controller.HandlePhaseChanged(phase));

    public Framebuffer? NeedsFramebuffer(int width, int height)
    {
        if (IsDetached)
        {
            return null;
        }
        var framebuffer = new Framebuffer(width, height);
        bool video;
        lock (_gate)
        {
            if (_detached)
            {
                framebuffer.Release();
                return null;
            }
            _pipeline.AttachFramebuffer(framebuffer);
            video = _isVideo;
            if (video)
            {
                _pipeline.BeginVideo();
            }
        }
        Post(() => _controller.HandleScreenChanged(width, height, video, resized: true));
        return framebuffer;
    }

    public void FramebufferUpdated(Rect dirtyRect, double arrival)
    {
        int? picture;
        try
        {
            lock (_gate)
            {
                if (_detached)
                {
                    return;
                }
                picture = _pipeline.UpdateFramebuffer(dirtyRect);
            }
        }
        catch (Exception ex)
        {
            Post(() => _controller.DrawingFailed(ex));
            return;
        }
        if (picture is { } ready)
        {
            PictureReady(ready, arrival, capture: null, composed: null);
        }
    }

    public void VideoFormatChanged(VideoFormat format)
    {
        bool started;
        (int Width, int Height) size = default;
        lock (_gate)
        {
            if (_detached)
            {
                return;
            }
            _decoder.SetFormat(format);
            started = !_isVideo;
            _isVideo = true;
            if (started)
            {
                _pipeline.BeginVideo();
                size = _pipeline.ScreenSize;
            }
        }
        if (started)
        {
            Post(() => _controller.HandleScreenChanged(size.Width, size.Height, video: true, resized: false));
        }
    }

    public void VideoStopped(MediaFailure? failure)
    {
        AudioPlayer? player;
        (int Width, int Height) size;
        lock (_gate)
        {
            if (_detached)
            {
                return;
            }
            _decoder.Reset();
            _isVideo = false;
            player = _audioPlayer;
            _audioPlayer = null;
            _pipeline.EndVideo();
            size = _pipeline.ScreenSize;
        }
        player?.Dispose();
        Post(() =>
        {
            _controller.HandleScreenChanged(size.Width, size.Height, video: false, resized: false);
            if (failure is not null)
            {
                _controller.FailHighPerformance(failure);
            }
        });
    }

    public void ReceivedVideo(VideoAccessUnit unit)
    {
        if (!IsDetached)
        {
            _decoder.Decode(unit);
        }
    }

    private void DecodedVideo(DecodedVideoFrame frame)
    {
        var timing = frame.Timing;
        lock (_gate)
        {
            if (_detached)
            {
                frame.Release();
                return;
            }
            _pipeline.SetVideoFrame(frame, picture =>
                PictureReady(picture, timing.Arrival, timing.Capture, timing.Composed));
        }
    }

    public void AudioFormatChanged(AudioFormat format)
    {
        if (IsDetached)
        {
            return;
        }
        AudioPlayer? player = null;
        try
        {
            player = new AudioPlayer(
                format,
                error => Post(() =>
                {
                    lock (_gate)
                    {
                        if (!ReferenceEquals(_audioPlayer, player))
                        {
                            return;
                        }
                    }
                    _controller.AudioFailed(error);
                }));
        }
        catch (Exception ex)
        {
            Post(() => _controller.AudioFailed(ex));
        }

        AudioPlayer? previous;
        lock (_gate)
        {
            if (_detached)
            {
                previous = player;
            }
            else
            {
                previous = _audioPlayer;
                _audioPlayer = player;
            }
        }
        previous?.Dispose();
    }

    public void MicrophoneChanged(AudioFormat? format) =>
        Post(() => _controller.HandleMicrophoneFormat(format));

    public void ReceivedAudio(AudioAccessUnit unit)
    {
        AudioPlayer? player;
        lock (_gate)
        {
            player = _audioPlayer;
        }
        player?.Enqueue(unit);
    }

    public void DisplaysChanged(IReadOnlyList<RemoteDisplay> displays, DisplaySelection selection) =>
        Post(() => _controller.HandleDisplaysChanged(displays, selection));

    public void CursorChanged(CursorShape? cursor)
    {
        lock (_gate)
        {
            if (!_detached)
            {
                _pipeline.SetCursor(cursor);
            }
        }
    }

    public void ModeChanged(SessionMode mode) =>
        Post(() => _controller.HandleModeChanged(mode));

    public void CapabilitiesChanged(SessionCapabilities capabilities) =>
        Post(() => _controller.HandleCapabilitiesChanged(capabilities));

    public void ClipboardReceived(ClipboardContent content) =>
        Post(() => _controller.HandleClipboardReceived(content));

    public void CursorMoved(int x, int y) =>
        Post(() => _controller.HandleCursorMovedTo(new Point(x, y)));

    public void KeyboardSourceChanged(string? sourceId, bool secureInput) =>
        Post(() => _controller.HandleKeyboardSource(sourceId, secureInput));

    public void EventReceived(SessionEvent sessionEvent) =>
        Post(() => _controller.HandleSessionEvent(sessionEvent));

    public void FileTransferFinished(long id, string? name, FileTransferError? error) =>
        Post(() => _controller.HandleTransferFinished(id, name, error));

    public void DeviceInfoReceived(DeviceInfo device) =>
        Post(() => _controller.HandleDeviceInfo(device));

    public void DropDestination(long id, string path) =>
        Post(() => _controller.HandleDropDestination(id, path));

    public void RemoteDragChanged(IReadOnlyList<RemoteDragItem> items, byte[]? image) =>
        Post(() => _controller.HandleRemoteDrag(items, image));

    public void InfoChanged(SessionInfo info) =>
        Post(() => _controller.HandleInfoChanged(info));
}
