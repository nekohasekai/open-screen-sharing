using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Io.Nekohasekai.ScreenSharing.Model;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed class MacCursorAssets
{
    public const double Scale = 5.0;

    private const string SystemVersionPath = "/System/Library/CoreServices/SystemVersion.plist";
    private const string CursorFolderPath =
        "/System/Library/Frameworks/ApplicationServices.framework/Versions/A/Frameworks/HIServices.framework/Versions/A/Resources/cursors";
    private const string CursorAssetPath = "/System/Library/PrivateFrameworks/SkyLight.framework/Versions/A/Resources/CursorAsset";
    private const string ArrowName = "arrow";

    private static readonly Lazy<string> DownloadsRoot = new(() =>
    {
        var dir = Path.Combine(AppDirectory.RemoteCursors, "Downloads");
        AppDirectory.DeleteQuietly(dir);
        return dir;
    });

    // Cursor images of macOS 27.0.1 26A434: the arrow is com.apple.coregraphics.ArrowS (id 100) in SkyLight's
    // CursorAsset, the I-beam is its IBeamS, which HIServices cursors/ibeamhorizontal draws pixel for pixel, and the
    // rest are drawn from HIServices cursors/<name>, or cursors/macos27/<name> for closedhand, openhand and
    // pointinghand while the SwiftUI/Calistoga feature flag is on (HIServices 834, UUID
    // 185A502D-7E89-344D-9718-11FFB39205FF, _setCursorFromBundle 0x187e894d0..0x187e89534,
    // ____CalistogaEnabled_block_invoke 0x187eb0bb8..0x187eb0bd0).
    private static readonly Dictionary<ulong, string> Sources = new()
    {
        [0x550c_f3e1_2f82_e290] = ArrowName,
        [0x892a_7ece_621a_c8c5] = "ibeamhorizontal",
        [0x9ae3_c16e_5e50_bde8] = "ibeamvertical",
        [0xa1d0_4e5d_7b36_38c1] = "contextualmenu",
        [0x794a_89c5_f925_811d] = "pointinghand",
        [0x5064_4df7_03aa_9698] = "openhand",
        [0xbee3_f9de_b429_0ac6] = "closedhand",
        [0xc45e_03a9_8e56_c597] = "makealias",
        [0x404d_0f11_c243_6172] = "copy",
        [0x95ad_88c4_cc9e_3d42] = "notallowed",
        [0xbb6e_1a08_616b_a322] = "cross",
        [0x099f_7efb_ca83_ccba] = "zoomin",
        [0x1343_3771_90e9_03aa] = "zoomout",
        [0xd39b_94f8_38be_4e58] = "resizeleft",
        [0x42d8_bbc7_a95a_09ca] = "resizeright",
        [0x95e8_7116_9704_c06d] = "resizeleftright",
        [0xc462_9ef7_e72b_4692] = "resizeup",
        [0xddef_b65d_0e8d_7aa3] = "resizedown",
        [0x99fa_f011_b1d1_672a] = "resizeupdown",
        [0xc272_dbe8_fb06_c3b0] = "resizenorthsouth",
        [0x8d1c_c66a_b524_f521] = "resizenorth",
        [0x2168_3648_e46f_acfc] = "resizesouth",
        [0xbf87_b07e_efdd_81bf] = "resizeeastwest",
        [0x96f9_141f_df6a_48f0] = "resizewest",
        [0x248f_9773_6835_ac0d] = "resizeeast",
        [0x36a3_3a21_5de7_2d90] = "resizenorthwestsoutheast",
        [0xe533_934d_212c_e831] = "resizenorthwest",
        [0x1427_a75f_c243_7d9a] = "resizesoutheast",
        [0x8c24_bd91_dffa_9649] = "resizenortheastsouthwest",
        [0x5764_40b0_b8e8_5e5b] = "resizenortheast",
        [0x1653_1b30_a60c_ab6b] = "resizesouthwest",
    };

    private readonly string _directory;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PixelBitmap?> _images = new(StringComparer.Ordinal);

    public MacCursorAssets(LibsharingSession session)
    {
        var downloadDir = Path.Combine(DownloadsRoot.Value, Guid.NewGuid().ToString("D"));
        Directory.CreateDirectory(downloadDir);
        try
        {
            session.DownloadFiles([SystemVersionPath], downloadDir);
            var versionPlist = PropertyListReader.ReadFile(Path.Combine(downloadDir, "SystemVersion.plist")) as IReadOnlyDictionary<string, object?>;
            if (versionPlist is null ||
                !versionPlist.TryGetValue("ProductBuildVersion", out var rawBuild) ||
                rawBuild is not string build ||
                string.IsNullOrEmpty(build) ||
                !build.All(char.IsAsciiLetterOrDigit))
            {
                throw new InvalidDataException("SystemVersion.plist has no build version");
            }

            _directory = Path.Combine(AppDirectory.RemoteCursors, $"{build}@{(int)Scale}x");
            if (Directory.Exists(_directory))
            {
                return;
            }

            session.DownloadFiles([CursorFolderPath, CursorAssetPath], downloadDir);
            var renderedDir = Path.Combine(downloadDir, "rendered");
            Directory.CreateDirectory(renderedDir);
            var cursorsDir = Path.Combine(downloadDir, "cursors");
            var assetPath = Path.Combine(downloadDir, "CursorAsset");
            var assetBytes = File.Exists(assetPath) ? File.ReadAllBytes(assetPath) : null;

            foreach (var name in Sources.Values.Distinct(StringComparer.Ordinal))
            {
                PixelBitmap? bitmap;
                if (name == ArrowName)
                {
                    bitmap = assetBytes is not null ? ExtractArrowImage(assetBytes) : null;
                }
                else
                {
                    var modernDir = Path.Combine(cursorsDir, "macos27", name);
                    var targetDir = Directory.Exists(modernDir) ? modernDir : Path.Combine(cursorsDir, name);
                    bitmap = RenderPdfCursorAsync(targetDir).GetAwaiter().GetResult();
                }

                if (bitmap is null)
                {
                    continue;
                }

                File.WriteAllBytes(Path.Combine(renderedDir, $"{name}.png"), bitmap.EncodeAsync(BitmapEncoder.PngEncoderId, BitmapAlphaMode.Premultiplied).GetAwaiter().GetResult());
            }

            try
            {
                Directory.Move(renderedDir, _directory);
            }
            catch
            {
                if (!Directory.Exists(_directory))
                {
                    throw;
                }
            }
        }
        finally
        {
            AppDirectory.DeleteQuietly(downloadDir);
        }
    }

    public PixelBitmap? GetImage(ulong fingerprint)
    {
        if (!Sources.TryGetValue(fingerprint, out var name))
        {
            return null;
        }
        lock (_gate)
        {
            if (_images.TryGetValue(name, out var cached))
            {
                return cached;
            }
            PixelBitmap? image;
            try
            {
                image = PixelBitmap.Decode(File.ReadAllBytes(Path.Combine(_directory, $"{name}.png")));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                image = null;
            }
            _images[name] = image;
            return image;
        }
    }

    // HIServices _setCursorFromBundle defaults shadowcolor to black at 1/3 alpha, and _createScaledCursor draws
    // cursor.pdf into a DeviceRGB bitmap of the size times the scale rounded up, keeping the shadow offset and blur in
    // device pixels at every scale (HIServices 834, macOS 27.0.1 26A434, UUID 185A502D-7E89-344D-9718-11FFB39205FF,
    // _setCursorFromBundle 0x187e89638..0x187e89644, _createScaledCursor 0x187e89d0c..0x187e89e1c).
    private static async Task<PixelBitmap?> RenderPdfCursorAsync(string folder)
    {
        var pdfPath = Path.Combine(folder, "cursor.pdf");
        var plistPath = Path.Combine(folder, "info.plist");
        if (!File.Exists(pdfPath) || !File.Exists(plistPath))
        {
            return null;
        }

        IReadOnlyDictionary<string, object?>? info;
        try
        {
            info = PropertyListReader.ReadFile(plistPath) as IReadOnlyDictionary<string, object?>;
        }
        catch
        {
            return null;
        }
        if (info is null)
        {
            return null;
        }

        var frames = GetNumber(info, "frames", 1.0);
        if ((int)Math.Round(frames) != 1)
        {
            return null;
        }

        double[] shadowColor = [0.0, 0.0, 0.0, 1.0 / 3.0];
        if (info.TryGetValue("shadowcolor", out var rawColor) && rawColor is IReadOnlyList<object?> colorList)
        {
            for (var i = 0; i < Math.Min(4, colorList.Count); i++)
            {
                if (ToDouble(colorList[i]) is { } component)
                {
                    shadowColor[i] = component;
                }
            }
        }

        var blur = GetNumber(info, "blur", 0.0);
        var shadowOffsetX = GetNumber(info, "shadowoffsetx", 0.0);
        var shadowOffsetY = GetNumber(info, "shadowoffsety", 0.0);

        byte[] contentPixels;
        int width;
        int height;
        try
        {
            var pdfFile = await StorageFile.GetFileFromPathAsync(pdfPath);
            var document = await PdfDocument.LoadFromFileAsync(pdfFile);
            if (document.PageCount < 1)
            {
                return null;
            }
            using var page = document.GetPage(0);
            var mediaBox = page.Dimensions.MediaBox;
            width = (int)Math.Ceiling(mediaBox.Width * Scale);
            height = (int)Math.Ceiling(mediaBox.Height * Scale);
            if (width <= 0 || height <= 0 || width > 2048 || height > 2048)
            {
                return null;
            }

            using var stream = new InMemoryRandomAccessStream();
            var renderOptions = new PdfPageRenderOptions
            {
                DestinationWidth = (uint)width,
                DestinationHeight = (uint)height,
                BackgroundColor = Color.FromArgb(0, 0, 0, 0),
                BitmapEncoderId = BitmapEncoder.PngEncoderId,
            };
            await page.RenderToStreamAsync(stream, renderOptions);
            stream.Seek(0);
            using var rendered = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(rendered);
            if (PixelBitmap.Decode(rendered.ToArray()) is not { } content || content.Width != width || content.Height != height)
            {
                return null;
            }
            contentPixels = content.Pixels;
        }
        catch
        {
            return null;
        }

        var shadowAlpha = Math.Clamp(shadowColor[3], 0.0, 1.0);
        if (shadowAlpha <= 0.001)
        {
            return new PixelBitmap(width, height, contentPixels);
        }

        var alphaPlane = new float[width * height];
        for (var i = 0; i < alphaPlane.Length; i++)
        {
            alphaPlane[i] = contentPixels[(i * 4) + 3] / 255.0f;
        }

        // CGContextSetShadow's blur is twice the standard deviation of its Gaussian, as WebKit relies on when it
        // hands CSS shadow blur radii to CoreGraphics unchanged.
        var sigma = blur * 0.5;
        if (sigma > 0.25)
        {
            alphaPlane = BlurAlphaGaussian(alphaPlane, width, height, sigma);
        }

        var sr = Math.Clamp(shadowColor[0], 0.0, 1.0);
        var sg = Math.Clamp(shadowColor[1], 0.0, 1.0);
        var sb = Math.Clamp(shadowColor[2], 0.0, 1.0);
        var dx = shadowOffsetX;
        var dy = -shadowOffsetY;

        var composited = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var idx = (y * width) + x;
                var sa = SampleBilinear(alphaPlane, width, height, x - dx, y - dy) * shadowAlpha;

                var dstB = sb * sa;
                var dstG = sg * sa;
                var dstR = sr * sa;
                var dstA = sa;

                var p = idx * 4;
                var fgB = contentPixels[p] / 255.0;
                var fgG = contentPixels[p + 1] / 255.0;
                var fgR = contentPixels[p + 2] / 255.0;
                var fgA = contentPixels[p + 3] / 255.0;

                var invFgA = 1.0 - fgA;
                var outB = fgB + (dstB * invFgA);
                var outG = fgG + (dstG * invFgA);
                var outR = fgR + (dstR * invFgA);
                var outA = fgA + (dstA * invFgA);

                composited[p] = (byte)Math.Clamp((int)Math.Round(outB * 255.0), 0, 255);
                composited[p + 1] = (byte)Math.Clamp((int)Math.Round(outG * 255.0), 0, 255);
                composited[p + 2] = (byte)Math.Clamp((int)Math.Round(outR * 255.0), 0, 255);
                composited[p + 3] = (byte)Math.Clamp((int)Math.Round(outA * 255.0), 0, 255);
            }
        }

        return new PixelBitmap(width, height, composited);
    }

    private static float[] BlurAlphaGaussian(float[] src, int width, int height, double sigma)
    {
        var radius = Math.Clamp((int)Math.Ceiling(sigma * 3.0), 1, 64);
        var kernel = new float[(radius * 2) + 1];
        var sum = 0.0;
        var twoSigmaSq = 2.0 * sigma * sigma;
        for (var i = -radius; i <= radius; i++)
        {
            var w = Math.Exp(-(i * i) / twoSigmaSq);
            kernel[i + radius] = (float)w;
            sum += w;
        }
        var invSum = (float)(1.0 / sum);
        for (var i = 0; i < kernel.Length; i++)
        {
            kernel[i] *= invSum;
        }

        var temp = new float[width * height];
        for (var y = 0; y < height; y++)
        {
            var rowBase = y * width;
            for (var x = 0; x < width; x++)
            {
                var acc = 0.0f;
                for (var k = -radius; k <= radius; k++)
                {
                    var sx = x + k;
                    if ((uint)sx < (uint)width)
                    {
                        acc += src[rowBase + sx] * kernel[k + radius];
                    }
                }
                temp[rowBase + x] = acc;
            }
        }

        var dst = new float[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var acc = 0.0f;
                for (var k = -radius; k <= radius; k++)
                {
                    var sy = y + k;
                    if ((uint)sy < (uint)height)
                    {
                        acc += temp[(sy * width) + x] * kernel[k + radius];
                    }
                }
                dst[(y * width) + x] = acc;
            }
        }
        return dst;
    }

    private static double SampleBilinear(float[] plane, int width, int height, double fx, double fy)
    {
        var x0 = (int)Math.Floor(fx);
        var y0 = (int)Math.Floor(fy);
        var wx = fx - x0;
        var wy = fy - y0;

        double At(int x, int y) =>
            (uint)x < (uint)width && (uint)y < (uint)height ? plane[(y * width) + x] : 0.0;

        var v00 = At(x0, y0);
        var v10 = At(x0 + 1, y0);
        var v01 = At(x0, y0 + 1);
        var v11 = At(x0 + 1, y0 + 1);

        var top = (v00 * (1.0 - wx)) + (v10 * wx);
        var bottom = (v01 * (1.0 - wx)) + (v11 * wx);
        return (top * (1.0 - wy)) + (bottom * wy);
    }

    // CursorAsset is a fat Mach-O whose only export, _cursors, starts __DATA_CONST,__const: {u32 id, descriptor
    // pointer} pairs up to a null pointer. Descriptor: f64 width, height, hotX, hotY (points), u64 frames,
    // f32 duration, u64 image count, image pointers. Image: u64 pixel width, frame pixel height, f64 hotX, hotY
    // (pixels), then premultiplied BGRA rows with frames stacked vertically. Pointers are
    // DYLD_CHAINED_PTR_ARM64E_USERLAND24 rebases whose low 32 bits are the address (SkyLight 953.5.5, macOS 27.0.1
    // 26A434, UUID 8A3B348E-4637-3685-92D0-6CBC2F36A234, ___cursor_asset_data_block_invoke 0x1870b5d90..0x1870b5dc4,
    // _CGXUpdateHardwareColorCursors 0x1874f53d4..0x1874f54b0).
    private static PixelBitmap? ExtractArrowImage(ReadOnlySpan<byte> data)
    {
        static uint? ReadU32Le(ReadOnlySpan<byte> data, long offset) =>
            offset >= 0 && offset + 4 <= data.Length
                ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice((int)offset, 4))
                : null;

        static uint? ReadU32Be(ReadOnlySpan<byte> data, long offset) =>
            offset >= 0 && offset + 4 <= data.Length
                ? BinaryPrimitives.ReadUInt32BigEndian(data.Slice((int)offset, 4))
                : null;

        static ulong? ReadU64Le(ReadOnlySpan<byte> data, long offset) =>
            offset >= 0 && offset + 8 <= data.Length
                ? BinaryPrimitives.ReadUInt64LittleEndian(data.Slice((int)offset, 8))
                : null;

        static string ReadName16(ReadOnlySpan<byte> data, long offset)
        {
            var span = data.Slice((int)offset, 16);
            var zero = span.IndexOf((byte)0);
            return Encoding.UTF8.GetString(zero >= 0 ? span[..zero] : span);
        }

        long slice = 0;
        if (ReadU32Be(data, 0) == 0xcafe_babeu && ReadU32Be(data, 4) is { } archCount)
        {
            long? foundSlice = null;
            for (var i = 0; i < archCount; i++)
            {
                if (ReadU32Be(data, 8 + (i * 20)) == 0x0100_000cu &&
                    ReadU32Be(data, 8 + (i * 20) + 8) is { } archOffset)
                {
                    foundSlice = archOffset;
                    break;
                }
            }
            if (foundSlice is null)
            {
                return null;
            }
            slice = foundSlice.Value;
        }

        if (ReadU32Le(data, slice) != 0xfeed_facfu || ReadU32Le(data, slice + 16) is not { } commandCount)
        {
            return null;
        }

        var segments = new List<(long Address, long Size, long Offset)>();
        long? table = null;
        var command = slice + 32;
        for (var i = 0; i < commandCount; i++)
        {
            if (ReadU32Le(data, command) is not { } kind || ReadU32Le(data, command + 4) is not { } cmdSize || cmdSize < 8)
            {
                return null;
            }
            if (kind == 0x19 &&
                ReadU64Le(data, command + 24) is { } address &&
                ReadU64Le(data, command + 40) is { } fileOff &&
                ReadU64Le(data, command + 48) is { } length &&
                ReadU32Le(data, command + 64) is { } sectionCount)
            {
                segments.Add(((long)address, (long)length, (long)fileOff));
                for (var s = 0; s < sectionCount; s++)
                {
                    var sec = command + 72 + (s * 80);
                    if (sec + 40 > data.Length)
                    {
                        return null;
                    }
                    if (ReadName16(data, sec + 16) == "__DATA_CONST" &&
                        ReadName16(data, sec) == "__const" &&
                        ReadU64Le(data, sec + 32) is { } secAddr)
                    {
                        table = (long)secAddr;
                    }
                }
            }
            command += cmdSize;
        }

        long? FileOffset(long address)
        {
            foreach (var seg in segments)
            {
                if (address >= seg.Address && address < seg.Address + seg.Size)
                {
                    return slice + seg.Offset + (address - seg.Address);
                }
            }
            return null;
        }

        long? ReadRebasedPointer(ReadOnlySpan<byte> data, long address) =>
            FileOffset(address) is { } fo && ReadU64Le(data, fo) is { } raw
                ? (long)(raw & 0xffff_ffffUL)
                : null;

        if (table is not { } entry)
        {
            return null;
        }

        while (true)
        {
            if (FileOffset(entry) is not { } idOff ||
                ReadU32Le(data, idOff) is not { } id ||
                ReadRebasedPointer(data, entry + 8) is not { } descriptor ||
                descriptor == 0)
            {
                return null;
            }
            entry += 16;
            if (id != 100)
            {
                continue;
            }

            if (FileOffset(descriptor) is not { } baseOff ||
                ReadU64Le(data, baseOff) is not { } widthBits ||
                ReadU64Le(data, baseOff + 0x20) is not { } frames ||
                ReadU64Le(data, baseOff + 0x30) is not { } imageCount ||
                frames > 1 ||
                imageCount >= 16)
            {
                return null;
            }

            var logicalWidth = BitConverter.UInt64BitsToDouble(widthBits);
            var targetPixelWidth = (long)Math.Round(logicalWidth * Scale);
            for (var index = 0; index < (int)imageCount; index++)
            {
                if (ReadRebasedPointer(data, descriptor + 0x38 + (index * 8)) is not { } imgPtr ||
                    FileOffset(imgPtr) is not { } imgOff ||
                    ReadU64Le(data, imgOff) is not { } pw ||
                    ReadU64Le(data, imgOff + 8) is not { } ph)
                {
                    return null;
                }
                var pixelWidth = (long)pw;
                var pixelHeight = (long)ph;
                var byteLen = pixelWidth * pixelHeight * 4;
                if (pixelWidth != targetPixelWidth ||
                    pixelWidth <= 0 ||
                    pixelHeight <= 0 ||
                    pixelHeight >= 4096 ||
                    imgOff + 0x20 + byteLen > data.Length)
                {
                    continue;
                }

                var pixels = data.Slice((int)(imgOff + 0x20), (int)byteLen).ToArray();
                return new PixelBitmap((int)pixelWidth, (int)pixelHeight, pixels);
            }
            return null;
        }
    }

    private static double GetNumber(IReadOnlyDictionary<string, object?> dict, string key, double fallback) =>
        dict.TryGetValue(key, out var value) && ToDouble(value) is { } number ? number : fallback;

    private static double? ToDouble(object? value) => value switch
    {
        double number => number,
        long number => number,
        _ => null,
    };
}

internal static class PropertyListReader
{
    public static object? ReadFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.AsSpan().StartsWith("bplist00"u8))
        {
            return ReadBinaryPlist(bytes);
        }

        using var ms = new MemoryStream(bytes);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
        };
        using var reader = XmlReader.Create(ms, settings);
        var doc = XDocument.Load(reader);
        var root = doc.Root;
        if (root is null || root.Name.LocalName != "plist")
        {
            throw new InvalidDataException("Invalid XML property list.");
        }
        var first = root.Elements().FirstOrDefault();
        return first is not null ? ParseXmlElement(first) : null;
    }

    private static object? ParseXmlElement(XElement element)
    {
        switch (element.Name.LocalName)
        {
            case "dict":
            {
                var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                using var enumerator = element.Elements().GetEnumerator();
                while (enumerator.MoveNext())
                {
                    if (enumerator.Current.Name.LocalName != "key")
                    {
                        continue;
                    }
                    var key = enumerator.Current.Value;
                    if (!enumerator.MoveNext())
                    {
                        break;
                    }
                    map[key] = ParseXmlElement(enumerator.Current);
                }
                return map;
            }
            case "array":
                return element.Elements().Select(ParseXmlElement).ToArray();
            case "string":
            case "date":
                return element.Value;
            case "integer":
                return long.TryParse(element.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0L;
            case "real":
                return double.TryParse(element.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0.0;
            case "true":
                return true;
            case "false":
                return false;
            case "data":
                return Convert.FromBase64String(element.Value.Trim());
            default:
                return null;
        }
    }

    private static object? ReadBinaryPlist(ReadOnlySpan<byte> data)
    {
        if (data.Length < 40)
        {
            throw new InvalidDataException("Binary plist too short.");
        }

        var trailer = data[(data.Length - 32)..];
        int offsetIntSize = trailer[6];
        int objectRefSize = trailer[7];
        var numObjects = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer.Slice(8, 8));
        var topObject = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer.Slice(16, 8));
        var offsetTableOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer.Slice(24, 8));

        if (offsetIntSize is < 1 or > 8 || objectRefSize is < 1 or > 8 || numObjects <= 0)
        {
            throw new InvalidDataException("Invalid binary plist header.");
        }

        var bytes = data.ToArray();

        ulong ReadSizedUInt(int pos, int size)
        {
            ulong val = 0;
            for (var i = 0; i < size; i++)
            {
                val = (val << 8) | bytes[pos + i];
            }
            return val;
        }

        int GetObjectOffset(long objRef)
        {
            var tablePos = (int)(offsetTableOffset + (objRef * offsetIntSize));
            return (int)ReadSizedUInt(tablePos, offsetIntSize);
        }

        (int Count, int PayloadPos) ReadLength(int markerPos, int lowNibble)
        {
            if (lowNibble != 0x0F)
            {
                return (lowNibble, markerPos + 1);
            }
            var intMarker = bytes[markerPos + 1];
            var byteLen = 1 << (intMarker & 0x0F);
            var len = (int)ReadSizedUInt(markerPos + 2, byteLen);
            return (len, markerPos + 2 + byteLen);
        }

        object? ReadObject(long objRef, int depth)
        {
            if (depth > 32 || objRef < 0 || objRef >= numObjects)
            {
                return null;
            }
            var pos = GetObjectOffset(objRef);
            var marker = bytes[pos];
            var kind = (marker & 0xF0) >> 4;
            var info = marker & 0x0F;

            switch (kind)
            {
                case 0x0:
                    return info switch
                    {
                        0x08 => false,
                        0x09 => true,
                        _ => null,
                    };
                case 0x1:
                {
                    var byteLen = 1 << info;
                    return (long)ReadSizedUInt(pos + 1, byteLen);
                }
                case 0x2:
                {
                    var byteLen = 1 << info;
                    return byteLen switch
                    {
                        4 => (double)BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(pos + 1, 4)),
                        8 => BinaryPrimitives.ReadDoubleBigEndian(bytes.AsSpan(pos + 1, 8)),
                        _ => 0.0,
                    };
                }
                case 0x4:
                {
                    var (len, start) = ReadLength(pos, info);
                    return bytes.AsSpan(start, len).ToArray();
                }
                case 0x5:
                {
                    var (len, start) = ReadLength(pos, info);
                    return Encoding.ASCII.GetString(bytes, start, len);
                }
                case 0x6:
                {
                    var (charLen, start) = ReadLength(pos, info);
                    return Encoding.BigEndianUnicode.GetString(bytes, start, charLen * 2);
                }
                case 0xA:
                {
                    var (count, start) = ReadLength(pos, info);
                    var arr = new object?[count];
                    for (var i = 0; i < count; i++)
                    {
                        var childRef = (long)ReadSizedUInt(start + (i * objectRefSize), objectRefSize);
                        arr[i] = ReadObject(childRef, depth + 1);
                    }
                    return arr;
                }
                case 0xD:
                {
                    var (count, start) = ReadLength(pos, info);
                    var valsStart = start + (count * objectRefSize);
                    var dict = new Dictionary<string, object?>(count, StringComparer.Ordinal);
                    for (var i = 0; i < count; i++)
                    {
                        var kRef = (long)ReadSizedUInt(start + (i * objectRefSize), objectRefSize);
                        var vRef = (long)ReadSizedUInt(valsStart + (i * objectRefSize), objectRefSize);
                        if (ReadObject(kRef, depth + 1) is string keyStr)
                        {
                            dict[keyStr] = ReadObject(vRef, depth + 1);
                        }
                    }
                    return dict;
                }
                default:
                    return null;
            }
        }

        return ReadObject(topObject, 0);
    }
}
