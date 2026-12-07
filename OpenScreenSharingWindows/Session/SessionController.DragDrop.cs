using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private sealed class DropDelivery(int loading)
    {
        public string? Destination;
        public bool Discards;
        public int Loading = loading;
        public readonly List<(string Path, bool Temporary)> Waiting = [];

        public bool IsSettled => Destination is not null || Discards;
    }

    private readonly Dictionary<long, DropDelivery> _drops = [];
    private DropTarget? _dropTarget;
    private long? _dragId;
    private RemoteDragOffer? _remoteDragOffer;
    private bool _holdsPointer;
    private bool _remoteDragActive;

    public DropTarget? CurrentDropTarget
    {
        get => _dropTarget;
        private set
        {
            if (_dropTarget == value)
            {
                return;
            }
            _dropTarget = value;
            Notify(nameof(CurrentDropTarget));
        }
    }

    public void DropEntered(IReadOnlyList<string> names)
    {
        if (!CanTransferFiles)
        {
            return;
        }
        if (_capabilities.HasFlag(SessionCapabilities.DragToRemote) && IsControlling && _session is { } session)
        {
            try
            {
                _dragId = session.StartDrop(names);
                CurrentDropTarget = DropTarget.Pointer;
                return;
            }
            catch (Exception)
            {
            }
        }
        CurrentDropTarget = DropTarget.Desktop;
    }

    public void DropMoved(Point point)
    {
        if (_dragId is null)
        {
            return;
        }
        MovePointer(point);
        if (!_pointerButtons.HasFlag(PointerButtons.Primary))
        {
            Press(PointerButtons.Primary, 1);
        }
    }

    public void DropExited()
    {
        CurrentDropTarget = null;
        if (_dragId is not { } id)
        {
            return;
        }
        _dragId = null;
        _session?.CancelDrag(id);
        Release(PointerButtons.Primary);
    }

    public Action<string?, string, Exception?> BeginDrop(IReadOnlyList<string> files, int stagingCount)
    {
        CurrentDropTarget = null;
        var dragId = _dragId;
        if (dragId is { } id)
        {
            _dragId = null;
            Release(PointerButtons.Primary);
            // The Mac sends no destination when the window under the pointer refuses the drop, as
            // Finder's search results such as Recents do.
            DiscardPendingDrops();
            _drops[id] = new DropDelivery(files.Count + stagingCount);
        }
        foreach (var path in files)
        {
            DroppedFileLoaded(dragId, path, temporary: false, Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), error: null);
        }
        return (path, name, error) => DroppedFileLoaded(dragId, path, temporary: true, name, error);
    }

    private void DroppedFileLoaded(long? dragId, string? path, bool temporary, string name, Exception? error)
    {
        if (dragId is not { } id || !_drops.TryGetValue(id, out var delivery))
        {
            if (path is not null)
            {
                UploadFile(path, "~/Desktop", temporary);
            }
            else
            {
                CurrentAlert = AlertState.Failure(L.Tr("File Transfer Failed"), name, error);
            }
            return;
        }

        delivery.Loading--;
        if (path is null)
        {
            if (!delivery.Discards)
            {
                CurrentAlert = AlertState.Failure(L.Tr("File Transfer Failed"), name, error);
            }
        }
        else if (delivery.Discards)
        {
            if (temporary)
            {
                AppDirectory.DeleteQuietly(path);
            }
        }
        else if (delivery.Destination is { } destination)
        {
            UploadFile(path, destination, temporary);
        }
        else
        {
            delivery.Waiting.Add((path, temporary));
        }

        if (delivery.Loading <= 0 && delivery.IsSettled)
        {
            _drops.Remove(id);
        }
    }

    internal void HandleDropDestination(long id, string path)
    {
        if (!_drops.TryGetValue(id, out var delivery) || delivery.IsSettled)
        {
            return;
        }
        delivery.Destination = path;
        foreach (var file in delivery.Waiting)
        {
            UploadFile(file.Path, path, file.Temporary);
        }
        delivery.Waiting.Clear();
        if (delivery.Loading <= 0)
        {
            _drops.Remove(id);
        }
    }

    private void DiscardPendingDrops()
    {
        foreach (var (id, delivery) in _drops)
        {
            if (delivery.IsSettled)
            {
                continue;
            }
            delivery.Discards = true;
            foreach (var file in delivery.Waiting.Where(file => file.Temporary))
            {
                AppDirectory.DeleteQuietly(file.Path);
            }
            delivery.Waiting.Clear();
            if (delivery.Loading <= 0)
            {
                _drops.Remove(id);
            }
        }
    }

    internal void HandleRemoteDrag(IReadOnlyList<RemoteDragItem> items, byte[]? image)
    {
        _remoteDragActive = items.Count > 0;
        // ScreensharingAgent ends a canceled remote drag with an empty 0x20 event, and sends nothing else for
        // the cancel request (ScreensharingAgent 756.36.5.2, macOS 27.0.1 26A434,
        // UUID DA1CD9BA-97A1-3758-B425-00FA34B428A3, sub_100012544 0x100012644..0x10001266c,
        // sub_100022378 0x100022434..0x100022448).
        if (!_remoteDragActive && _holdsPointer)
        {
            _holdsPointer = false;
            if (IsControlling)
            {
                SendPointer(_pointerButtons);
            }
        }

        if (!_remoteDragActive ||
            !_capabilities.HasFlag(SessionCapabilities.DragFromRemote) ||
            !IsControlling ||
            !_pointerButtons.HasFlag(PointerButtons.Primary))
        {
            _remoteDragOffer = null;
            return;
        }
        _remoteDragOffer = new RemoteDragOffer(items, image is { Length: > 0 } ? PixelBitmap.Decode(image) : null);
    }

    public RemoteDragOffer? TakeRemoteDrag()
    {
        if (_remoteDragOffer is not { } offer || !IsControlling)
        {
            return null;
        }
        _remoteDragOffer = null;
        return offer;
    }

    // ScreensharingAgent cancels the Mac's drag by activating Finder and then posting Escape
    // (ScreensharingAgent 756.36.5.2, macOS 27.0.1 26A434, UUID DA1CD9BA-97A1-3758-B425-00FA34B428A3,
    // sub_100022890 0x100022924..0x100022b94); a button released before that drops the items where the pointer is.
    public void CancelRemoteDrag()
    {
        if (!_remoteDragActive || _session is not { } session)
        {
            Release(PointerButtons.Primary);
            return;
        }
        _holdsPointer = true;
        try
        {
            session.CancelRemoteDrag();
        }
        catch (Exception ex)
        {
            _holdsPointer = false;
            CurrentAlert = AlertState.Failure(L.Tr("Drag Failed"), ex);
        }
        Release(PointerButtons.Primary);
    }
}
