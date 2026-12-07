using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed unsafe partial class ScreenDrag(SessionController controller)
{
    private const int DvEFormatEtc = unchecked((int)0x80040064);
    private const int DvELindex = unchecked((int)0x80040068);
    private const int DvETymed = unchecked((int)0x80040069);
    private const int OleEAdviseNotSupported = unchecked((int)0x80040003);
    private const int DragDropSDrop = 0x00040100;
    private const int DragDropSCancel = 0x00040101;
    private const int DragDropSUseDefaultCursors = 0x00040102;
    private const uint MkLButton = 0x0001;
    private const uint DvaspectContent = 1;
    private const uint DatadirGet = 1;
    private const uint TymedHGlobal = 1;
    private const uint TymedIStream = 4;
    private const uint DropEffectCopy = 1;
    private const uint StgmShareDenyWrite = 0x00000020;
    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeNormal = 0x80;
    private const uint FdAttributes = 0x00000004;
    private const uint FdWritesTime = 0x00000020;
    private const uint FdFileSize = 0x00000040;
    private const uint FdProgressUi = 0x00004000;
    private const uint FdUnicode = 0x80000000;
    private const int FileDescriptorSize = 592;
    private const int MaxPath = 260;
    private const uint ShgfiSysIconIndex = 0x000004000;
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const int ShilExtraLarge = 2;
    private const uint IldTransparent = 0x00000001;
    private const uint DdwmUpdateWindow = 0x0402;

    private static readonly Guid DataObjectIid = new("0000010e-0000-0000-c000-000000000046");
    private static readonly Guid DropSourceIid = new("00000121-0000-0000-c000-000000000046");
    private static readonly Guid ImageListIid = new("46eb5926-582e-4017-9fdf-e8998daa0950");
    private static readonly Guid DragDropHelperClsid = new("4657278a-411b-11d2-839a-00c04fd918d0");
    private static readonly ushort FileDescriptorFormat = (ushort)Win32.RegisterClipboardFormatW("FileGroupDescriptorW");
    private static readonly ushort FileContentsFormat = (ushort)Win32.RegisterClipboardFormatW("FileContents");
    private static readonly ushort IsShowingLayeredFormat = (ushort)Win32.RegisterClipboardFormatW("IsShowingLayered");
    private static readonly ushort DragWindowFormat = (ushort)Win32.RegisterClipboardFormatW("DragWindow");
    private static readonly SearchValues<char> InvalidFileNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());
    private static bool _oleInitialized;

    public bool IsDragging { get; private set; }

    public void DragOut(RemoteDragOffer offer, nint window, double pixelsPerImagePixel)
    {
        if (!_oleInitialized)
        {
            _oleInitialized = Win32.OleInitialize(0) >= 0;
        }
        var data = new RemoteFiles(controller, offer.Items);
        var unknown = Win32.ComWrappers.GetOrCreateComInterfaceForObject(data, CreateComInterfaceFlags.None);
        Marshal.QueryInterface(unknown, in DataObjectIid, out var dataObject);
        Marshal.QueryInterface(unknown, in DropSourceIid, out var dropSource);
        Marshal.Release(unknown);
        try
        {
            var image = offer.Image is { } cursor ? ImageBitmap(cursor, pixelsPerImagePixel) : default;
            if (image.Handle == 0 && offer.Items.Count > 0)
            {
                image = IconBitmap(offer.Items[0]);
            }
            if (image.Handle != 0)
            {
                SetDragImage(dataObject, image);
            }
            IsDragging = true;
            _ = Win32.SHDoDragDrop(window, dataObject, dropSource, DropEffectCopy, out _);
        }
        finally
        {
            IsDragging = false;
            Marshal.Release(dropSource);
            Marshal.Release(dataObject);
            data.DragEnded();
        }
    }

    private static (nint Handle, int Width, int Height) ImageBitmap(PixelBitmap image, double pixelsPerImagePixel)
    {
        var width = Math.Max(1, (int)Math.Round(image.Width * pixelsPerImagePixel));
        var height = Math.Max(1, (int)Math.Round(image.Height * pixelsPerImagePixel));
        var bitmap = image.Resized(width, height).CreateDib();
        return bitmap == 0 ? default : (bitmap, width, height);
    }

    private static (nint Handle, int Width, int Height) IconBitmap(RemoteDragItem item)
    {
        ShFileInfo info;
        if (Win32.SHGetFileInfoW(
                item.Name.Length > 0 ? item.Name : "_",
                item.IsFolder ? FileAttributeDirectory : FileAttributeNormal,
                &info,
                (uint)sizeof(ShFileInfo),
                ShgfiSysIconIndex | ShgfiUseFileAttributes) == 0)
        {
            return default;
        }
        if (Win32.SHGetImageList(ShilExtraLarge, ImageListIid, out var listPointer) < 0)
        {
            return default;
        }
        var list = Win32.WrapComObject<IImageList>(listPointer);
        var result = list.GetIcon(info.IconIndex, IldTransparent, out var icon);
        Win32.FinalRelease(list);
        if (result < 0)
        {
            return default;
        }
        var hasInfo = Win32.GetIconInfo(icon, out var iconInfo);
        _ = Win32.DestroyIcon(icon);
        if (!hasInfo)
        {
            return default;
        }
        try
        {
            BitmapObject color;
            if (iconInfo.Color == 0 || Win32.GetObjectW(iconInfo.Color, sizeof(BitmapObject), &color) == 0)
            {
                return default;
            }
            var width = color.Width;
            var height = color.Height;
            var header = BitmapInfoHeader.TopDown32(width, height);
            void* bits;
            var bitmap = Win32.CreateDIBSection(0, &header, Win32.DibRgbColors, &bits, 0, 0);
            if (bitmap == 0)
            {
                return default;
            }
            var mask = new uint[width * height];
            var dc = Win32.GetDC(0);
            bool copied;
            fixed (uint* maskBits = mask)
            {
                copied = Win32.GetDIBits(dc, iconInfo.Color, 0, (uint)height, bits, &header, 0) == height &&
                         Win32.GetDIBits(dc, iconInfo.Mask, 0, (uint)height, maskBits, &header, 0) == height;
            }
            _ = Win32.ReleaseDC(0, dc);
            if (!copied)
            {
                _ = Win32.DeleteObject(bitmap);
                return default;
            }
            var pixels = new Span<uint>(bits, width * height);
            var hasAlpha = pixels.ContainsAnyExceptInRange(0u, 0x00FFFFFFu);
            for (var i = 0; i < pixels.Length; i++)
            {
                var pixel = pixels[i];
                var alpha = hasAlpha ? pixel >> 24 : (mask[i] & 0xFFFFFF) == 0 ? 255u : 0u;
                pixels[i] = (alpha << 24) |
                            ((((pixel >> 16) & 0xFF) * alpha / 255) << 16) |
                            ((((pixel >> 8) & 0xFF) * alpha / 255) << 8) |
                            ((pixel & 0xFF) * alpha / 255);
            }
            return (bitmap, width, height);
        }
        finally
        {
            _ = Win32.DeleteObject(iconInfo.Mask);
            if (iconInfo.Color != 0)
            {
                _ = Win32.DeleteObject(iconInfo.Color);
            }
        }
    }

    private static void SetDragImage(nint dataObject, (nint Handle, int Width, int Height) image)
    {
        IDragSourceHelper helper;
        try
        {
            helper = Win32.CreateComObject<IDragSourceHelper>(DragDropHelperClsid);
        }
        catch (COMException)
        {
            _ = Win32.DeleteObject(image.Handle);
            return;
        }
        var drag = new ShDragImage
        {
            Width = image.Width,
            Height = image.Height,
            OffsetX = image.Width / 2,
            OffsetY = image.Height / 2,
            Bitmap = image.Handle,
            ColorKey = 0xFFFFFFFF,
        };
        if (helper.InitializeFromBitmap(&drag, dataObject) < 0)
        {
            _ = Win32.DeleteObject(image.Handle);
        }
        Win32.FinalRelease(helper);
    }

    private static string FileName(string name) =>
        string.Create(name.Length, name, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = InvalidFileNameChars.Contains(source[i]) ? '_' : source[i];
            }
        });

    private sealed record Entry(string Name, bool IsFolder, string? LocalPath, int Item);

    [GeneratedComClass]
    internal sealed partial class RemoteFiles : IDataObject, IDataObjectAsyncCapability, IDropSource
    {
        private readonly SessionController _controller;
        private readonly IReadOnlyList<RemoteDragItem> _items;
        private readonly string _staging = Path.Combine(AppDirectory.Drags, Guid.NewGuid().ToString("D"));
        private readonly Task<string>?[] _downloads;
        private readonly CancellationTokenSource _cancellation = new();
        private readonly Lock _gate = new();
        private readonly Dictionary<ushort, byte[]> _stored = [];
        private List<Entry>? _entries;
        private volatile bool _dropped;
        private bool _async = true;
        private bool _inOperation;
        private bool _dragEnded;

        public RemoteFiles(SessionController controller, IReadOnlyList<RemoteDragItem> items)
        {
            _controller = controller;
            _items = items;
            _downloads = new Task<string>?[items.Count];
        }

        public void DragEnded()
        {
            lock (_gate)
            {
                _dragEnded = true;
                if (_inOperation)
                {
                    return;
                }
            }
            Close();
        }

        private void Close()
        {
            UiDispatcher.Run(() =>
            {
                if (_cancellation.IsCancellationRequested)
                {
                    return;
                }
                _cancellation.Cancel();
                Task[] downloads;
                lock (_gate)
                {
                    downloads = _downloads.OfType<Task<string>>().ToArray();
                }
                _ = Task.WhenAll(downloads).ContinueWith(_ => AppDirectory.DeleteQuietly(_staging), TaskScheduler.Default);
            });
        }

        private Task<string> Download(int item)
        {
            TaskCompletionSource<Task<string>> started;
            Task<string> download;
            lock (_gate)
            {
                if (_downloads[item] is { } existing)
                {
                    return existing;
                }
                started = new TaskCompletionSource<Task<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
                download = _downloads[item] = started.Task.Unwrap();
            }
            UiDispatcher.Run(() => started.SetResult(_controller.DownloadFile(
                _items[item],
                Path.Combine(_staging, item.ToString(CultureInfo.InvariantCulture)),
                _cancellation.Token)));
            return download;
        }

        private string? Fetch(int item)
        {
            var task = Download(item);
            if (!task.IsCompleted)
            {
                var handle = ((IAsyncResult)task).AsyncWaitHandle;
                if (UiDispatcher.HasThreadAccess)
                {
                    var native = handle.SafeWaitHandle.DangerousGetHandle();
                    _ = Win32.CoWaitForMultipleHandles(Win32.CowaitDispatchWindowMessages | Win32.CowaitDispatchCalls, Win32.Infinite, 1, &native, out _);
                }
                else
                {
                    handle.WaitOne();
                }
            }
            return task.IsCompletedSuccessfully ? task.Result : null;
        }

        private List<Entry>? Entries()
        {
            if (!_dropped)
            {
                return _items.Select((item, i) => new Entry(FileName(item.Name), item.IsFolder, null, i)).ToList();
            }
            if (_entries is { } entries)
            {
                return entries;
            }
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsFolder)
                {
                    _ = Download(i);
                }
            }
            entries = [];
            for (var i = 0; i < _items.Count; i++)
            {
                if (!_items[i].IsFolder)
                {
                    var download = _downloads[i];
                    entries.Add(new Entry(FileName(_items[i].Name), false, download is { IsCompletedSuccessfully: true } ? download.Result : null, i));
                }
                else if (Fetch(i) is { } folder)
                {
                    AddFolder(entries, folder, Path.GetFileName(folder));
                }
                else
                {
                    return null;
                }
            }
            return _entries = entries;
        }

        private static void AddFolder(List<Entry> entries, string folder, string name)
        {
            entries.Add(new Entry(name, true, folder, -1));
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                entries.Add(new Entry(name + '\\' + Path.GetFileName(file), false, file, -1));
            }
            foreach (var child in Directory.EnumerateDirectories(folder))
            {
                AddFolder(entries, child, name + '\\' + Path.GetFileName(child));
            }
        }

        private static nint Descriptor(List<Entry> entries)
        {
            var global = Win32.GlobalAlloc(Win32.GmemMoveable | Win32.GmemZeroInit, (nuint)(4 + (entries.Count * FileDescriptorSize)));
            var bytes = (byte*)Win32.GlobalLock(global);
            *(uint*)bytes = (uint)entries.Count;
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var descriptor = bytes + 4 + (i * FileDescriptorSize);
                var flags = FdUnicode | FdProgressUi | FdAttributes;
                Unsafe.WriteUnaligned(descriptor + 36, entry.IsFolder ? FileAttributeDirectory : FileAttributeNormal);
                if (entry.LocalPath is { } path)
                {
                    FileSystemInfo info = entry.IsFolder ? new DirectoryInfo(path) : new FileInfo(path);
                    flags |= FdWritesTime;
                    Unsafe.WriteUnaligned(descriptor + 56, info.LastWriteTimeUtc.ToFileTimeUtc());
                    if (info is FileInfo file)
                    {
                        flags |= FdFileSize;
                        Unsafe.WriteUnaligned(descriptor + 64, (uint)(file.Length >> 32));
                        Unsafe.WriteUnaligned(descriptor + 68, (uint)file.Length);
                    }
                }
                Unsafe.WriteUnaligned(descriptor, flags);
                entry.Name.AsSpan(0, Math.Min(entry.Name.Length, MaxPath - 1)).CopyTo(new Span<char>(descriptor + 72, MaxPath));
            }
            _ = Win32.GlobalUnlock(global);
            return global;
        }

        private static nint Global(byte[] contents)
        {
            var global = Win32.GlobalAlloc(Win32.GmemMoveable, (nuint)contents.Length);
            contents.CopyTo(new Span<byte>((void*)Win32.GlobalLock(global), contents.Length));
            _ = Win32.GlobalUnlock(global);
            return global;
        }

        public int GetData(FormatEtc* format, StgMedium* medium)
        {
            *medium = default;
            if (format->Aspect != DvaspectContent)
            {
                return DvEFormatEtc;
            }
            try
            {
                if (format->Format == FileDescriptorFormat)
                {
                    if ((format->Tymed & TymedHGlobal) == 0)
                    {
                        return DvETymed;
                    }
                    if (Entries() is not { } entries)
                    {
                        return Win32.ErrorCancelled;
                    }
                    medium->Tymed = TymedHGlobal;
                    medium->Handle = Descriptor(entries);
                    return Win32.SOk;
                }
                if (format->Format == FileContentsFormat)
                {
                    if ((format->Tymed & TymedIStream) == 0)
                    {
                        return DvETymed;
                    }
                    if (Entries() is not { } entries)
                    {
                        return Win32.ErrorCancelled;
                    }
                    if ((uint)format->Index >= (uint)entries.Count || entries[format->Index].IsFolder)
                    {
                        return DvELindex;
                    }
                    var entry = entries[format->Index];
                    if ((entry.LocalPath ?? Fetch(entry.Item)) is not { } path)
                    {
                        return Win32.ErrorCancelled;
                    }
                    var result = Win32.SHCreateStreamOnFileEx(path, StgmShareDenyWrite, FileAttributeNormal, false, 0, out var stream);
                    if (result < 0)
                    {
                        return result;
                    }
                    medium->Tymed = TymedIStream;
                    medium->Handle = stream;
                    return Win32.SOk;
                }
                lock (_gate)
                {
                    if (!_stored.TryGetValue(format->Format, out var contents))
                    {
                        return DvEFormatEtc;
                    }
                    if ((format->Tymed & TymedHGlobal) == 0)
                    {
                        return DvETymed;
                    }
                    medium->Tymed = TymedHGlobal;
                    medium->Handle = Global(contents);
                    return Win32.SOk;
                }
            }
            catch (Exception ex)
            {
                return ex.HResult < 0 ? ex.HResult : Win32.EFail;
            }
        }

        public int GetDataHere(FormatEtc* format, StgMedium* medium) => Win32.ENotImpl;

        public int QueryGetData(FormatEtc* format)
        {
            if (format->Aspect != DvaspectContent)
            {
                return DvEFormatEtc;
            }
            if (format->Format == FileContentsFormat)
            {
                return (format->Tymed & TymedIStream) != 0 ? Win32.SOk : DvETymed;
            }
            bool stored;
            lock (_gate)
            {
                stored = _stored.ContainsKey(format->Format);
            }
            if (format->Format == FileDescriptorFormat || stored)
            {
                return (format->Tymed & TymedHGlobal) != 0 ? Win32.SOk : DvETymed;
            }
            return DvEFormatEtc;
        }

        public int GetCanonicalFormatEtc(FormatEtc* format, FormatEtc* result)
        {
            result->TargetDevice = 0;
            return Win32.ENotImpl;
        }

        public int SetData(FormatEtc* format, StgMedium* medium, int release)
        {
            if (format->Aspect != DvaspectContent || medium->Tymed != TymedHGlobal)
            {
                return DvETymed;
            }
            var size = (int)Win32.GlobalSize(medium->Handle);
            var contents = new ReadOnlySpan<byte>((void*)Win32.GlobalLock(medium->Handle), size).ToArray();
            _ = Win32.GlobalUnlock(medium->Handle);
            lock (_gate)
            {
                _stored[format->Format] = contents;
            }
            if (release != 0)
            {
                Win32.ReleaseStgMedium(medium);
            }
            return Win32.SOk;
        }

        public int EnumFormatEtc(uint direction, nint* enumerator)
        {
            if (direction != DatadirGet)
            {
                return Win32.ENotImpl;
            }
            ushort[] stored;
            lock (_gate)
            {
                stored = [.. _stored.Keys];
            }
            FormatEtc[] formats =
            [
                new() { Format = FileDescriptorFormat, Aspect = DvaspectContent, Index = -1, Tymed = TymedHGlobal },
                new() { Format = FileContentsFormat, Aspect = DvaspectContent, Index = -1, Tymed = TymedIStream },
                .. stored.Select(format => new FormatEtc { Format = format, Aspect = DvaspectContent, Index = -1, Tymed = TymedHGlobal }),
            ];
            fixed (FormatEtc* pointer = formats)
            {
                return Win32.SHCreateStdEnumFmtEtc((uint)formats.Length, pointer, out *enumerator);
            }
        }

        public int DAdvise(FormatEtc* format, uint flags, nint sink, uint* connection) => OleEAdviseNotSupported;

        public int DUnadvise(uint connection) => OleEAdviseNotSupported;

        public int EnumDAdvise(nint* enumerator) => OleEAdviseNotSupported;

        public int SetAsyncMode(int async)
        {
            _async = async != 0;
            return Win32.SOk;
        }

        public int GetAsyncMode(int* async)
        {
            *async = _async ? 1 : 0;
            return Win32.SOk;
        }

        public int StartOperation(nint bindContext)
        {
            _dropped = true;
            lock (_gate)
            {
                _inOperation = true;
            }
            return Win32.SOk;
        }

        public int InOperation(int* inOperation)
        {
            lock (_gate)
            {
                *inOperation = _inOperation ? 1 : 0;
            }
            return Win32.SOk;
        }

        public int EndOperation(int result, nint bindContext, uint effects)
        {
            lock (_gate)
            {
                _inOperation = false;
                if (!_dragEnded)
                {
                    return Win32.SOk;
                }
            }
            Close();
            return Win32.SOk;
        }

        public int QueryContinueDrag(int escapePressed, uint keyState)
        {
            if (escapePressed != 0)
            {
                return DragDropSCancel;
            }
            if ((keyState & MkLButton) != 0)
            {
                return Win32.SOk;
            }
            _dropped = true;
            return DragDropSDrop;
        }

        // The shell drag image helper reports a layered drag image by storing a nonzero "IsShowingLayered"
        // and its window handle as "DragWindow" through SetData; the source then sets the cursor itself and
        // posts the undocumented DDWM_UPDATEWINDOW (WM_USER + 2) to that window to refresh the image.
        public int GiveFeedback(uint effect)
        {
            byte[]? window;
            lock (_gate)
            {
                if (!_stored.TryGetValue(IsShowingLayeredFormat, out var layered) || layered.Length < 4 || BitConverter.ToInt32(layered) == 0)
                {
                    return DragDropSUseDefaultCursors;
                }
                _stored.TryGetValue(DragWindowFormat, out window);
            }
            _ = Win32.SetCursor(Win32.LoadCursorW(0, Win32.IdcArrow));
            if (window is { Length: >= 4 })
            {
                _ = Win32.PostMessageW((nint)BitConverter.ToUInt32(window), DdwmUpdateWindow, 0, 0);
            }
            return Win32.SOk;
        }
    }
}
