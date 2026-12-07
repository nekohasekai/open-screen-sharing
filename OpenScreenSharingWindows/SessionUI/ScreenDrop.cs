using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed class ScreenDrop : IDisposable
{
    private readonly RemoteScreenControl _view;
    private readonly SessionController _controller;
    private readonly ScreenDrag _drag;
    private int _generation;
    private Task<IReadOnlyList<IStorageItem>?>? _items;

    public ScreenDrop(RemoteScreenControl view, SessionController controller, ScreenDrag drag)
    {
        _view = view;
        _controller = controller;
        _drag = drag;
        view.DragEnter += OnDragEnter;
        view.DragOver += OnDragOver;
        view.DragLeave += OnDragLeave;
        view.Drop += OnDrop;
    }

    public void Dispose()
    {
        _generation++;
        _view.DragEnter -= OnDragEnter;
        _view.DragOver -= OnDragOver;
        _view.DragLeave -= OnDragLeave;
        _view.Drop -= OnDrop;
    }

    private static string DisplayName(IStorageItem item) => item.Name.Length > 0 ? item.Name : L.Tr("Item");

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.None;
        if (_drag.IsDragging || !_controller.CanTransferFiles || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }
        _items = Enter(e.DataView, ++_generation);
        OnDragOver(sender, e);
    }

    private async Task<IReadOnlyList<IStorageItem>?> Enter(DataPackageView data, int generation)
    {
        try
        {
            var items = await data.GetStorageItemsAsync();
            if (generation != _generation || items.Count == 0 || !_controller.CanTransferFiles)
            {
                return null;
            }
            _controller.DropEntered(items
                .Select(item => item.IsOfType(StorageItemTypes.Folder) ? DisplayName(item) + "/" : DisplayName(item))
                .ToArray());
            return items;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        switch (_items)
        {
            case { IsCompleted: false }:
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.Handled = true;
                break;
            case { Result: not null }:
                _controller.DropMoved(_view.ImagePoint(e.GetPosition(_view)));
                var target = _controller.CurrentDropTarget;
                e.AcceptedOperation = target is null ? DataPackageOperation.None : DataPackageOperation.Copy;
                e.DragUIOverride.IsCaptionVisible = target == DropTarget.Pointer;
                e.DragUIOverride.IsGlyphVisible = target == DropTarget.Pointer;
                e.Handled = true;
                break;
            default:
                e.AcceptedOperation = DataPackageOperation.None;
                break;
        }
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        _generation++;
        if (_items is { } items)
        {
            _items = null;
            if (items is { IsCompletedSuccessfully: true, Result: not null })
            {
                _controller.DropExited();
            }
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (_items is not { } pending)
        {
            return;
        }
        _items = null;
        e.Handled = true;
        var point = _view.ImagePoint(e.GetPosition(_view));
        var deferral = pending.IsCompleted ? null : e.GetDeferral();
        try
        {
            if (await pending is not { } items)
            {
                e.AcceptedOperation = DataPackageOperation.None;
                return;
            }
            _controller.DropMoved(point);
            if (_controller.CurrentDropTarget is null)
            {
                e.AcceptedOperation = DataPackageOperation.None;
                _controller.DropExited();
                return;
            }

            List<string> files = [];
            List<IStorageItem> staged = [];
            foreach (var item in items)
            {
                if (item.Path.Length > 0 && Path.Exists(item.Path))
                {
                    files.Add(item.Path);
                }
                else
                {
                    staged.Add(item);
                }
            }
            var loaded = _controller.BeginDrop(files, staged.Count);
            e.AcceptedOperation = DataPackageOperation.Copy;

            var batch = Path.Combine(AppDirectory.Drops, Guid.NewGuid().ToString("D"));
            foreach (var item in staged)
            {
                _ = Stage(item, Path.Combine(batch, Guid.NewGuid().ToString("D")), loaded);
            }
        }
        finally
        {
            deferral?.Complete();
        }
    }

    private static async Task Stage(IStorageItem item, string folder, Action<string?, string, Exception?> loaded)
    {
        var name = DisplayName(item);
        try
        {
            var target = await StorageFolder.GetFolderFromPathAsync(Directory.CreateDirectory(folder).FullName);
            string path;
            if (item is IStorageFolder source)
            {
                var copy = await target.CreateFolderAsync(name, CreationCollisionOption.GenerateUniqueName);
                await CopyFolder(source, copy);
                path = copy.Path;
            }
            else
            {
                path = (await ((IStorageFile)item).CopyAsync(target, name, NameCollisionOption.GenerateUniqueName)).Path;
            }
            loaded(path, name, null);
        }
        catch (Exception ex)
        {
            AppDirectory.DeleteQuietly(folder);
            loaded(null, name, ex);
        }
    }

    private static async Task CopyFolder(IStorageFolder source, StorageFolder target)
    {
        foreach (var item in await source.GetItemsAsync())
        {
            switch (item)
            {
                case IStorageFile file:
                    await file.CopyAsync(target, DisplayName(file), NameCollisionOption.GenerateUniqueName);
                    break;
                case IStorageFolder folder:
                    await CopyFolder(folder, await target.CreateFolderAsync(DisplayName(folder), CreationCollisionOption.GenerateUniqueName));
                    break;
            }
        }
    }
}
