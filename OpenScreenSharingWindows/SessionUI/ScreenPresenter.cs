using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

internal sealed class ScreenPresenter : IDisposable
{
    private const int IdleFramesBeforePause = 30;

    private readonly RemoteScreenControl _screen;
    private readonly SessionController _controller;
    private readonly SwapChainPanel _panel;
    private DisplayPipeline.Snapshot? _lastSnapshot;
    private bool _isRenderingSubscribed;
    private bool _needsRender = true;
    private bool _renderedThisFrame;
    private int _idleFrames;
    private bool _isOccluded;
    private bool _disposed;

    public ScreenPresenter(RemoteScreenControl screen, SessionController controller, SwapChainPanel panel)
    {
        _screen = screen;
        _controller = controller;
        _panel = panel;
        try
        {
            Renderer = new ScreenRenderer(
                deviceChanged: controller.NotifyD3D11DeviceReady,
                failed: ex => UiDispatcher.Post(() => controller.DrawingFailed(ex)));
            Renderer.AttachSwapChainPanel(panel);
        }
        catch (Exception ex)
        {
            controller.DrawingFailed(ex);
        }
        controller.Pipeline.SetWakeHandler(() => UiDispatcher.Post(OnPipelineWoke));
    }

    public ScreenRenderer? Renderer { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Pause();
        _controller.Pipeline.SetWakeHandler(null);
        SetLastSnapshot(null);
        Renderer?.AttachSwapChainPanel(null);
        Renderer?.Dispose();
    }

    public void SetOccluded(bool occluded)
    {
        _isOccluded = occluded;
        if (occluded)
        {
            Pause();
        }
        else
        {
            SetNeedsRender();
        }
    }

    public void SetNeedsRender()
    {
        _needsRender = true;
        Wake();
    }

    public void Pause()
    {
        if (_isRenderingSubscribed)
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
            _isRenderingSubscribed = false;
        }
    }

    private void Wake()
    {
        if (_isOccluded || _disposed)
        {
            return;
        }
        _idleFrames = 0;
        if (!_isRenderingSubscribed)
        {
            CompositionTarget.Rendering += OnCompositionRendering;
            _isRenderingSubscribed = true;
        }
    }

    private void OnPipelineWoke()
    {
        if (_disposed || _isOccluded)
        {
            return;
        }
        Wake();
        if (_controller.Pipeline.IsSchedulingPresentation || _renderedThisFrame)
        {
            return;
        }
        if (_controller.Pipeline.Consume(MonotonicClock.Now) is not { } consumed)
        {
            return;
        }
        SetLastSnapshot(consumed);
        _renderedThisFrame = true;
        _needsRender = !RenderCurrentSnapshot();
    }

    private void OnCompositionRendering(object? sender, object e)
    {
        _renderedThisFrame = false;
        if (_disposed || _isOccluded)
        {
            Pause();
            return;
        }

        if (_controller.Pipeline.Consume(MonotonicClock.Now) is { } consumed)
        {
            SetLastSnapshot(consumed);
        }
        else if (!_needsRender)
        {
            _idleFrames++;
            if (_idleFrames > IdleFramesBeforePause && !_controller.Pipeline.IsSchedulingPresentation)
            {
                Pause();
            }
            return;
        }

        _idleFrames = 0;
        _renderedThisFrame = true;
        _needsRender = !RenderCurrentSnapshot();
    }

    private void SetLastSnapshot(DisplayPipeline.Snapshot? next)
    {
        if (ReferenceEquals(_lastSnapshot, next))
        {
            return;
        }
        _lastSnapshot?.Release();
        _lastSnapshot = next;
    }

    private bool RenderCurrentSnapshot()
    {
        var viewSize = _screen.ViewSize;
        if (Renderer is not { } renderer || viewSize.Width <= 0 || viewSize.Height <= 0)
        {
            return false;
        }

        if (_lastSnapshot is null)
        {
            SetLastSnapshot(_controller.Pipeline.GetSnapshot());
        }
        var snapshot = _lastSnapshot!;
        var pipeline = _controller.Pipeline;
        var epoch = snapshot.PresentationEpoch;
        if (new Size(snapshot.Width, snapshot.Height) != _controller.ImageSize || !pipeline.IsCurrentPresentation(epoch))
        {
            return false;
        }

        var imageRect = _screen.ImageRect;
        var scale = _screen.DisplayScale;
        var resolutionScale = _controller.PictureMatchesWindow ? _controller.ResolutionScale : 1.0;
        var cursorScale = Math.Max(
            scale * _controller.Info.FramebufferPixelsPerCursorPixel,
            1.0 / (_controller.Info.CursorPixelsPerPoint * resolutionScale));

        CursorShape? cursor = null;
        Rect? cursorRect = null;
        if (_screen.DrawnCursor(snapshot.Cursor, snapshot.CursorVisible, cursorScale) is { } drawn &&
            snapshot.CursorVisible &&
            _controller.Phase is SessionPhase.ConnectedPhase)
        {
            cursor = drawn;
            cursorRect = new Rect(
                imageRect.X + (snapshot.CursorPosition.X * scale) - (drawn.Hotspot.X * cursorScale),
                imageRect.Y + (snapshot.CursorPosition.Y * scale) - (drawn.Hotspot.Y * cursorScale),
                drawn.Image.Width / drawn.Scale * cursorScale,
                drawn.Image.Height / drawn.Scale * cursorScale);
        }

        var generation = snapshot.PictureGeneration;
        var run = _controller.DebugInfo.PresentationRun;
        var debugInfo = _controller.DebugInfo;
        var frame = new ScreenRenderer.Frame(
            Snapshot: snapshot,
            ImageRect: imageRect,
            ViewSize: viewSize,
            CompositionScaleX: _panel.CompositionScaleX,
            CompositionScaleY: _panel.CompositionScaleY,
            PixelsPerImagePixel: (float)(scale * _panel.CompositionScaleX),
            PixelsPerCursorPixel: (float)(cursorScale * _panel.CompositionScaleX),
            Cursor: cursor,
            CursorRect: cursorRect,
            AllowsHdr: _controller.HdrEnabled && _controller.CanUseHdr);

        return renderer.Render(
            frame,
            presented: time =>
            {
                if (generation is int picture && run is int activeRun && pipeline.IsCurrentPresentation(epoch))
                {
                    UiDispatcher.Post(() =>
                    {
                        if (pipeline.IsCurrentPresentation(epoch))
                        {
                            debugInfo.PicturePresented(picture, time, activeRun);
                        }
                    });
                }
            },
            failed: () => UiDispatcher.Post(() =>
            {
                if (!_disposed && pipeline.IsCurrentPresentation(epoch))
                {
                    SetNeedsRender();
                }
            }));
    }
}
