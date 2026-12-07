using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Io.Nekohasekai.ScreenSharing.Interop;
using Windows.Graphics.Imaging;

namespace Io.Nekohasekai.ScreenSharing.Session;

public static class ClipboardAccess
{
    private const string UtiUtf8PlainText = "public.utf8-plain-text";
    private const string UtiHtml = "public.html";
    private const string UtiPng = "public.png";
    private const string UtiJpeg = "public.jpeg";
    private const string UtiTiff = "public.tiff";
    private const string UtiUrl = "public.url";
    private const string UtiConcealed = "org.nspasteboard.ConcealedType";
    private const string UtiTransient = "org.nspasteboard.TransientType";

    private const uint CfDib = 8;
    private const uint CfUnicodeText = 13;
    private const uint CfDibV5 = 17;

    private const string CfHtmlHeader =
        "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";

    private static readonly uint CfHtml = Win32.RegisterClipboardFormatW("HTML Format");
    private static readonly uint CfPng = Win32.RegisterClipboardFormatW("PNG");
    private static readonly uint CfUrlW = Win32.RegisterClipboardFormatW("UniformResourceLocatorW");
    private static readonly uint CfExcludeMonitor = Win32.RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint CfCanIncludeInHistory = Win32.RegisterClipboardFormatW("CanIncludeInClipboardHistory");
    private static readonly uint CfCanUploadToCloud = Win32.RegisterClipboardFormatW("CanUploadToCloudClipboard");
    private static readonly uint CfViewerIgnore = Win32.RegisterClipboardFormatW("Clipboard Viewer Ignore");

    private static uint _ownChangeCount;
    private static ClipboardContent? _lastWritten;
    private static int _writeGeneration;

    public static uint ChangeCount => Win32.GetClipboardSequenceNumber();

    public static bool IsOwnChange(uint changeCount) => changeCount != 0 && changeCount == _ownChangeCount;

    public static async Task<(ClipboardContent Content, uint ChangeCount)> ReadAsync()
    {
        if (await Task.Run(() => ReadFlavors()) is not { } read)
        {
            return (ClipboardContent.Empty, 0);
        }
        var (flavors, bitmap, changeCount) = read;
        if (bitmap is not null)
        {
            flavors[UtiPng] = await bitmap.EncodeAsync(BitmapEncoder.PngEncoderId, BitmapAlphaMode.Straight);
        }
        if (flavors.Count == 0 || (flavors.Count == 1 && flavors.ContainsKey(UtiConcealed)))
        {
            return (ClipboardContent.Empty, changeCount);
        }
        var content = new ClipboardContent([flavors]);
        if (content.Equals(_lastWritten))
        {
            _ownChangeCount = changeCount;
        }
        return (content, changeCount);
    }

    public static async Task<uint?> WriteAsync(ClipboardContent content, nint window)
    {
        var generation = Interlocked.Increment(ref _writeGeneration);
        _lastWritten = content;
        Dictionary<string, byte[]> primary = new(StringComparer.Ordinal);
        var concealed = false;
        foreach (var item in content.Items)
        {
            concealed |= item.ContainsKey(UtiConcealed) || item.ContainsKey(UtiTransient);
            foreach (var (type, data) in item)
            {
                primary.TryAdd(type, data);
            }
        }

        byte[]? png = null;
        PixelBitmap? bitmap = null;
        if (primary.TryGetValue(UtiPng, out var rawPng) && rawPng.Length > 0)
        {
            png = rawPng;
            bitmap = await Task.Run(() => PixelBitmap.Decode(rawPng));
        }
        else if ((primary.TryGetValue(UtiTiff, out var rawImage) && rawImage.Length > 0) ||
                 (primary.TryGetValue(UtiJpeg, out rawImage) && rawImage.Length > 0))
        {
            bitmap = await Task.Run(() => PixelBitmap.Decode(rawImage));
            if (bitmap is not null)
            {
                png = await bitmap.EncodeAsync(BitmapEncoder.PngEncoderId, BitmapAlphaMode.Premultiplied);
            }
        }

        var changeCount = await Task.Run(() => WriteFlavors(generation, primary, concealed, png, bitmap, window));
        if (changeCount is { } written)
        {
            _ownChangeCount = written;
        }
        return changeCount;
    }

    private static (Dictionary<string, byte[]> Flavors, PixelBitmap? Bitmap, uint ChangeCount)? ReadFlavors()
    {
        if (!TryOpenClipboard(0))
        {
            return null;
        }
        try
        {
            Dictionary<string, byte[]> flavors = new(StringComparer.Ordinal);
            PixelBitmap? bitmap = null;
            if (IsConcealedOnClipboard())
            {
                flavors[UtiConcealed] = [];
            }

            var text = ReadUnicodeString(CfUnicodeText)?
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
            if (!string.IsNullOrEmpty(text))
            {
                flavors[UtiUtf8PlainText] = Encoding.UTF8.GetBytes(text);
                if (Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) &&
                    (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                {
                    flavors[UtiUrl] = Encoding.UTF8.GetBytes(uri.AbsoluteUri);
                }
            }
            if (!flavors.ContainsKey(UtiUrl) && ReadUnicodeString(CfUrlW) is { } url && !string.IsNullOrWhiteSpace(url))
            {
                flavors[UtiUrl] = Encoding.UTF8.GetBytes(url.Trim());
            }

            if (ReadBytes(CfHtml) is { } rawHtml && StripCfHtml(rawHtml) is { Length: > 0 } html)
            {
                flavors[UtiHtml] = DeclaresCharset(html) ? html : [.. "<meta charset=\"utf-8\">"u8, .. html];
            }

            if (ReadBytes(CfPng) is { Length: > 8 } png)
            {
                flavors[UtiPng] = png;
            }
            else if ((ReadBytes(CfDibV5) ?? ReadBytes(CfDib)) is { } dib)
            {
                bitmap = DecodeDib(dib);
            }
            return (flavors, bitmap, Win32.GetClipboardSequenceNumber());
        }
        finally
        {
            _ = Win32.CloseClipboard();
        }
    }

    private static uint? WriteFlavors(
        int generation,
        Dictionary<string, byte[]> primary,
        bool concealed,
        byte[]? png,
        PixelBitmap? bitmap,
        nint window)
    {
        var plainText = primary.TryGetValue(UtiUtf8PlainText, out var utf8Bytes) && utf8Bytes.Length > 0
            ? Encoding.UTF8.GetString(utf8Bytes)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Replace("\n", "\r\n", StringComparison.Ordinal)
            : null;
        var urlText = primary.TryGetValue(UtiUrl, out var urlBytes)
            ? Encoding.UTF8.GetString(urlBytes).Trim('\0', ' ', '\r', '\n')
            : "";
        var cfHtml = primary.TryGetValue(UtiHtml, out var htmlBytes) && htmlBytes.Length > 0
            ? BuildCfHtml(htmlBytes)
            : null;
        var dib = bitmap is not null ? BuildBottomUpDib(bitmap) : null;
        if (plainText is null && urlText.Length == 0 && cfHtml is null && png is not { Length: > 0 } && dib is null)
        {
            return null;
        }

        if (!TryOpenClipboard(window))
        {
            return null;
        }
        try
        {
            if (generation != Volatile.Read(ref _writeGeneration))
            {
                return null;
            }
            _ = Win32.EmptyClipboard();
            if (concealed)
            {
                SetClipboardDword(CfExcludeMonitor, 1);
                SetClipboardDword(CfCanIncludeInHistory, 0);
                SetClipboardDword(CfCanUploadToCloud, 0);
                SetClipboardDword(CfViewerIgnore, 1);
            }
            if (plainText is not null)
            {
                SetUnicodeString(CfUnicodeText, plainText);
            }
            if (urlText.Length > 0)
            {
                SetUnicodeString(CfUrlW, urlText);
                if (plainText is null)
                {
                    SetUnicodeString(CfUnicodeText, urlText);
                }
            }
            if (cfHtml is not null)
            {
                SetClipboardBytes(CfHtml, cfHtml);
            }
            if (png is { Length: > 0 })
            {
                SetClipboardBytes(CfPng, png);
            }
            if (dib is not null)
            {
                SetClipboardBytes(CfDib, dib);
            }
            return Win32.GetClipboardSequenceNumber();
        }
        finally
        {
            _ = Win32.CloseClipboard();
        }
    }

    private static bool TryOpenClipboard(nint window)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (Win32.OpenClipboard(window))
            {
                return true;
            }
            if (attempt == 20)
            {
                return false;
            }
            Thread.Sleep(25);
        }
    }

    private static bool IsConcealedOnClipboard() =>
        Win32.IsClipboardFormatAvailable(CfExcludeMonitor) ||
        Win32.IsClipboardFormatAvailable(CfViewerIgnore) ||
        (ReadBytes(CfCanIncludeInHistory) is { Length: >= 4 } history && BitConverter.ToUInt32(history) == 0);

    private static byte[]? ReadBytes(uint format)
    {
        var handle = Win32.GetClipboardData(format);
        if (handle == 0)
        {
            return null;
        }
        var locked = Win32.GlobalLock(handle);
        if (locked == 0)
        {
            return null;
        }
        try
        {
            var size = (long)Win32.GlobalSize(handle);
            if (size <= 0 || size > 256 * 1024 * 1024)
            {
                return null;
            }
            var buffer = new byte[(int)size];
            Marshal.Copy(locked, buffer, 0, buffer.Length);
            return buffer;
        }
        finally
        {
            _ = Win32.GlobalUnlock(handle);
        }
    }

    private static string? ReadUnicodeString(uint format)
    {
        if (ReadBytes(format) is not { } bytes)
        {
            return null;
        }
        var chars = MemoryMarshal.Cast<byte, char>(bytes);
        var end = chars.IndexOf('\0');
        return new string(end >= 0 ? chars[..end] : chars);
    }

    private static unsafe void SetClipboardBytes(uint format, ReadOnlySpan<byte> bytes)
    {
        var global = Win32.GlobalAlloc(Win32.GmemMoveable, (nuint)bytes.Length);
        if (global == 0)
        {
            return;
        }
        var locked = Win32.GlobalLock(global);
        if (locked == 0)
        {
            _ = Win32.GlobalFree(global);
            return;
        }
        bytes.CopyTo(new Span<byte>((void*)locked, bytes.Length));
        _ = Win32.GlobalUnlock(global);
        if (Win32.SetClipboardData(format, global) == 0)
        {
            _ = Win32.GlobalFree(global);
        }
    }

    private static void SetUnicodeString(uint format, string value) =>
        SetClipboardBytes(format, MemoryMarshal.AsBytes((value + '\0').AsSpan()));

    private static void SetClipboardDword(uint format, uint value) =>
        SetClipboardBytes(format, BitConverter.GetBytes(value));

    private static byte[] StripCfHtml(ReadOnlySpan<byte> raw)
    {
        var end = raw.IndexOf((byte)0);
        var slice = end >= 0 ? raw[..end] : raw;
        if (slice.IsEmpty)
        {
            return [];
        }

        var header = Encoding.ASCII.GetString(slice[..Math.Min(slice.Length, 512)]);
        if (!header.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
        {
            return slice.ToArray();
        }
        var startFragment = ParseCfHtmlOffset(header, "StartFragment:");
        var endFragment = ParseCfHtmlOffset(header, "EndFragment:");
        if (startFragment >= 0 && endFragment > startFragment && endFragment <= slice.Length)
        {
            return slice[startFragment..endFragment].ToArray();
        }
        var startHtml = ParseCfHtmlOffset(header, "StartHTML:");
        var endHtml = ParseCfHtmlOffset(header, "EndHTML:");
        if (startHtml >= 0 && endHtml > startHtml && endHtml <= slice.Length)
        {
            return slice[startHtml..endHtml].ToArray();
        }

        const string beginMarker = "<!--StartFragment-->";
        const string endMarker = "<!--EndFragment-->";
        var text = Encoding.UTF8.GetString(slice);
        var begin = text.IndexOf(beginMarker, StringComparison.Ordinal);
        var finish = text.LastIndexOf(endMarker, StringComparison.Ordinal);
        return begin >= 0 && finish > begin + beginMarker.Length
            ? Encoding.UTF8.GetBytes(text[(begin + beginMarker.Length)..finish])
            : [];
    }

    private static int ParseCfHtmlOffset(string header, string key)
    {
        var index = header.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return -1;
        }
        var start = index + key.Length;
        var end = start;
        while (end < header.Length && char.IsAsciiDigit(header[end]))
        {
            end++;
        }
        return end > start && int.TryParse(header.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : -1;
    }

    private static bool DeclaresCharset(ReadOnlySpan<byte> html)
    {
        var head = Encoding.Latin1.GetString(html[..Math.Min(html.Length, 1024)]).TrimStart();
        if (!head.StartsWith("<meta", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var end = head.IndexOf('>');
        return head.AsSpan(0, end >= 0 ? end : head.Length).Contains("charset", StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] BuildCfHtml(ReadOnlySpan<byte> html)
    {
        var end = html.IndexOf((byte)0);
        var fragment = end >= 0 ? html[..end] : html;
        var prefix = "<html>\r\n<body>\r\n<!--StartFragment-->"u8;
        var suffix = "<!--EndFragment-->\r\n</body>\r\n</html>"u8;
        var startHtml = string.Format(CultureInfo.InvariantCulture, CfHtmlHeader, 0, 0, 0, 0).Length;
        var startFragment = startHtml + prefix.Length;
        var endFragment = startFragment + fragment.Length;
        var endHtml = endFragment + suffix.Length;
        var header = Encoding.ASCII.GetBytes(
            string.Format(CultureInfo.InvariantCulture, CfHtmlHeader, startHtml, endHtml, startFragment, endFragment));
        return [.. header, .. prefix, .. fragment, .. suffix, 0];
    }

    private static PixelBitmap? DecodeDib(byte[] dib)
    {
        if (dib.Length < 40)
        {
            return null;
        }
        var headerSize = BitConverter.ToUInt32(dib, 0);
        if (headerSize < 40 || headerSize > dib.Length)
        {
            return null;
        }
        var width = BitConverter.ToInt32(dib, 4);
        var rawHeight = BitConverter.ToInt32(dib, 8);
        var planes = BitConverter.ToUInt16(dib, 12);
        var bitCount = BitConverter.ToUInt16(dib, 14);
        var compression = BitConverter.ToUInt32(dib, 16);
        if (planes != 1 || width <= 0 || width > 16384 || rawHeight == 0 || Math.Abs(rawHeight) > 16384 ||
            bitCount is not (24 or 32) || compression is not (0 or 3))
        {
            return null;
        }

        var pixelOffset = (int)headerSize + (compression == 3 && headerSize == 40 ? 12 : 0);
        var height = Math.Abs(rawHeight);
        var sourceStride = ((width * bitCount) + 31) / 32 * 4;
        if (pixelOffset >= dib.Length || pixelOffset + ((long)sourceStride * height) > dib.Length)
        {
            return null;
        }

        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var source = pixelOffset + ((rawHeight < 0 ? y : height - 1 - y) * sourceStride);
            var target = y * width * 4;
            if (bitCount == 32)
            {
                dib.AsSpan(source, width * 4).CopyTo(pixels.AsSpan(target));
                continue;
            }
            for (var x = 0; x < width; x++)
            {
                dib.AsSpan(source + (x * 3), 3).CopyTo(pixels.AsSpan(target + (x * 4)));
                pixels[target + (x * 4) + 3] = 255;
            }
        }

        if (bitCount == 32 && !HasAlpha(pixels))
        {
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
        }
        return new PixelBitmap(width, height, pixels);

        static bool HasAlpha(byte[] pixels)
        {
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                {
                    return true;
                }
            }
            return false;
        }
    }

    private static byte[] BuildBottomUpDib(PixelBitmap image)
    {
        const int headerSize = 40;
        var rowBytes = image.Width * 4;
        var dib = new byte[headerSize + (rowBytes * image.Height)];
        BitConverter.TryWriteBytes(dib.AsSpan(0, 4), (uint)headerSize);
        BitConverter.TryWriteBytes(dib.AsSpan(4, 4), image.Width);
        BitConverter.TryWriteBytes(dib.AsSpan(8, 4), image.Height);
        BitConverter.TryWriteBytes(dib.AsSpan(12, 2), (ushort)1);
        BitConverter.TryWriteBytes(dib.AsSpan(14, 2), (ushort)32);
        BitConverter.TryWriteBytes(dib.AsSpan(20, 4), (uint)(rowBytes * image.Height));
        for (var y = 0; y < image.Height; y++)
        {
            image.Pixels.AsSpan((image.Height - 1 - y) * rowBytes, rowBytes).CopyTo(dib.AsSpan(headerSize + (y * rowBytes)));
        }
        return dib;
    }
}
