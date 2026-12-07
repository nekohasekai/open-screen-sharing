using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Io.Nekohasekai.ScreenSharing.Interop;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed class PixelBitmap
{
    private const int WicDecodeMetadataCacheOnDemand = 0;

    private static readonly Guid WicImagingFactoryClsid = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid WicPixelFormat32bppPBgra = new("6fddc324-4e03-4bfe-b185-3d77768dc910");

    public PixelBitmap(int width, int height, byte[] pixels, int bytesPerPixel = 4)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"Bitmap size {width}x{height}");
        }
        if (bytesPerPixel is not (1 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(bytesPerPixel));
        }
        if (pixels.Length < width * height * bytesPerPixel)
        {
            throw new ArgumentException("Pixel buffer is smaller than bitmap dimensions", nameof(pixels));
        }
        Width = width;
        Height = height;
        BytesPerPixel = bytesPerPixel;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public int BytesPerPixel { get; }

    public int BytesPerRow => Width * BytesPerPixel;

    public byte[] Pixels { get; }

    public static unsafe PixelBitmap Copy(nint data, int bytesPerRow, int width, int height)
    {
        var rowBytes = width * 4;
        var pixels = new byte[rowBytes * height];
        for (var y = 0; y < height; y++)
        {
            new ReadOnlySpan<byte>((byte*)data + ((long)y * bytesPerRow), rowBytes).CopyTo(pixels.AsSpan(y * rowBytes, rowBytes));
        }
        return new PixelBitmap(width, height, pixels);
    }

    public static unsafe PixelBitmap? Decode(byte[] data)
    {
        nint stream;
        fixed (byte* bytes = data)
        {
            stream = Win32.SHCreateMemStream(bytes, (uint)data.Length);
        }
        if (stream == 0)
        {
            return null;
        }
        IWICImagingFactory? factory = null;
        IWICBitmapDecoder? decoder = null;
        IWICBitmapSource? frame = null;
        IWICBitmapSource? converted = null;
        try
        {
            factory = Win32.CreateComObject<IWICImagingFactory>(WicImagingFactoryClsid);
            decoder = factory.CreateDecoderFromStream(stream, null, WicDecodeMetadataCacheOnDemand);
            frame = decoder.GetFrame(0);
            if (Win32.WICConvertBitmapSource(WicPixelFormat32bppPBgra, frame, out converted) < 0)
            {
                return null;
            }
            converted.GetSize(out var width, out var height);
            if (width == 0 || height == 0)
            {
                return null;
            }
            var pixels = new byte[width * height * 4];
            fixed (byte* buffer = pixels)
            {
                converted.CopyPixels(null, width * 4, (uint)pixels.Length, buffer);
            }
            return new PixelBitmap((int)width, (int)height, pixels);
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Win32.FinalRelease(converted);
            Win32.FinalRelease(frame);
            Win32.FinalRelease(decoder);
            Win32.FinalRelease(factory);
            Marshal.Release(stream);
        }
    }

    public unsafe nint CreateDib()
    {
        var header = BitmapInfoHeader.TopDown32(Width, Height);
        void* bits;
        var dib = Win32.CreateDIBSection(0, &header, Win32.DibRgbColors, &bits, 0, 0);
        if (dib != 0)
        {
            Pixels.AsSpan(0, BytesPerRow * Height).CopyTo(new Span<byte>(bits, BytesPerRow * Height));
        }
        return dib;
    }

    public async Task<byte[]> EncodeAsync(Guid encoderId, BitmapAlphaMode alphaMode, BitmapPropertySet? options = null)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = options is null
            ? await BitmapEncoder.CreateAsync(encoderId, stream)
            : await BitmapEncoder.CreateAsync(encoderId, stream, options);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, alphaMode, (uint)Width, (uint)Height, 96.0, 96.0, Pixels);
        await encoder.FlushAsync();
        stream.Seek(0);
        using var readStream = stream.AsStreamForRead();
        var encoded = new byte[readStream.Length];
        await readStream.ReadExactlyAsync(encoded);
        return encoded;
    }

    public WriteableBitmap ToWriteableBitmap()
    {
        var bitmap = new WriteableBitmap(Width, Height);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(Pixels, 0, BytesPerRow * Height);
        }
        bitmap.Invalidate();
        return bitmap;
    }

    public PixelBitmap Resized(int width, int height)
    {
        var source = this;
        while (source.Width / 2 >= width && source.Height / 2 >= height)
        {
            source = source.Halved();
        }
        return source.Resampled(width, height);
    }

    private PixelBitmap Halved()
    {
        var width = Width / 2;
        var height = Height / 2;
        var channels = BytesPerPixel;
        var halved = new byte[width * height * channels];
        for (var y = 0; y < height; y++)
        {
            var row0 = y * 2 * BytesPerRow;
            var row1 = row0 + BytesPerRow;
            var d = y * width * channels;
            for (var x = 0; x < width * channels; x++)
            {
                var s = ((x / channels) * 2 * channels) + (x % channels);
                halved[d + x] = (byte)((Pixels[row0 + s] + Pixels[row0 + s + channels] + Pixels[row1 + s] + Pixels[row1 + s + channels] + 2) >> 2);
            }
        }
        return new PixelBitmap(width, height, halved, channels);
    }

    private PixelBitmap Resampled(int width, int height)
    {
        if (width == Width && height == Height)
        {
            return this;
        }
        var channels = BytesPerPixel;
        var resized = new byte[width * height * channels];
        var scaleX = (float)Width / width;
        var scaleY = (float)Height / height;
        for (var y = 0; y < height; y++)
        {
            var fy = ((y + 0.5f) * scaleY) - 0.5f;
            var y0 = Math.Clamp((int)MathF.Floor(fy), 0, Height - 1);
            var y1 = Math.Min(y0 + 1, Height - 1);
            var wy = Math.Clamp(fy - y0, 0f, 1f);
            for (var x = 0; x < width; x++)
            {
                var fx = ((x + 0.5f) * scaleX) - 0.5f;
                var x0 = Math.Clamp((int)MathF.Floor(fx), 0, Width - 1);
                var x1 = Math.Min(x0 + 1, Width - 1);
                var wx = Math.Clamp(fx - x0, 0f, 1f);
                var p00 = ((y0 * Width) + x0) * channels;
                var p10 = ((y0 * Width) + x1) * channels;
                var p01 = ((y1 * Width) + x0) * channels;
                var p11 = ((y1 * Width) + x1) * channels;
                var d = ((y * width) + x) * channels;
                for (var c = 0; c < channels; c++)
                {
                    var top = (Pixels[p00 + c] * (1 - wx)) + (Pixels[p10 + c] * wx);
                    var bottom = (Pixels[p01 + c] * (1 - wx)) + (Pixels[p11 + c] * wx);
                    resized[d + c] = (byte)Math.Clamp((int)MathF.Round((top * (1 - wy)) + (bottom * wy)), 0, 255);
                }
            }
        }
        return new PixelBitmap(width, height, resized, channels);
    }
}
