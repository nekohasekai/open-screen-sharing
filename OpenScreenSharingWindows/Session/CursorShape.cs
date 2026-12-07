using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed record CursorShape(
    PixelBitmap Image,
    Point Hotspot,
    StandardCursor? Kind = null,
    PixelBitmap? Inversion = null,
    double Scale = 1.0)
{
    public CursorShape Styled(CursorStyle style, double cursorScale, double backingScale)
    {
        if (Kind is not { } kind)
        {
            return this;
        }
        var local = style switch
        {
            CursorStyle.SystemCursor => kind.SystemShape(backingScale),
            CursorStyle.ThemeCursor theme => CursorThemeStore.Shared.Theme(theme.Id)?.GetCursor(kind, backingScale),
            _ => null,
        };
        return local is null
            ? this
            : local with
            {
                Hotspot = new Point(local.Hotspot.X / cursorScale, local.Hotspot.Y / cursorScale),
                Scale = local.Scale * cursorScale,
            };
    }
}

public sealed unsafe class NativeCursor : IDisposable
{
    private NativeCursor(nint handle)
    {
        Handle = handle;
    }

    ~NativeCursor()
    {
        Destroy();
    }

    public nint Handle { get; private set; }

    public static NativeCursor? Create(CursorShape shape, double pixelScale)
    {
        var width = Math.Max(1, (int)Math.Round(shape.Image.Width * pixelScale / shape.Scale));
        var height = Math.Max(1, (int)Math.Round(shape.Image.Height * pixelScale / shape.Scale));
        var hotspotX = Math.Clamp((int)Math.Round(shape.Hotspot.X * pixelScale), 0, width - 1);
        var hotspotY = Math.Clamp((int)Math.Round(shape.Hotspot.Y * pixelScale), 0, height - 1);
        var image = shape.Image.Resized(width, height);
        var handle = shape.Inversion is { } inversion && IsMonochrome(shape.Image, inversion)
            ? CreateMonochrome(image, inversion.Resized(width, height), hotspotX, hotspotY)
            : 0;
        if (handle == 0)
        {
            handle = CreateColor(image, hotspotX, hotspotY);
        }
        return handle != 0 ? new NativeCursor(handle) : null;
    }

    public void Dispose()
    {
        Destroy();
        GC.SuppressFinalize(this);
    }

    private void Destroy()
    {
        if (Handle != 0)
        {
            _ = Win32.DestroyIcon(Handle);
            Handle = 0;
        }
    }

    private static bool IsMonochrome(PixelBitmap image, PixelBitmap inversion)
    {
        if (inversion.Width != image.Width || inversion.Height != image.Height)
        {
            return false;
        }
        var inverts = false;
        for (var p = 0; p < inversion.Pixels.Length; p++)
        {
            if (inversion.Pixels[p] >= 128)
            {
                inverts = true;
                continue;
            }
            var i = p * 4;
            var alpha = image.Pixels[i + 3];
            if (alpha is > 16 and < 239)
            {
                return false;
            }
            if (alpha >= 239)
            {
                var black = image.Pixels[i] <= 32 && image.Pixels[i + 1] <= 32 && image.Pixels[i + 2] <= 32;
                var white = image.Pixels[i] >= 223 && image.Pixels[i + 1] >= 223 && image.Pixels[i + 2] >= 223;
                if (!black && !white)
                {
                    return false;
                }
            }
        }
        return inverts;
    }

    private static nint CreateMonochrome(PixelBitmap image, PixelBitmap inversion, int hotspotX, int hotspotY)
    {
        var width = image.Width;
        var height = image.Height;
        var stride = (width + 15) / 16 * 2;
        var planes = new byte[stride * height * 2];
        var xorPlane = stride * height;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = (y * width) + x;
                var i = p * 4;
                var andByte = (y * stride) + (x >> 3);
                var bit = (byte)(0x80 >> (x & 7));
                if (inversion.Pixels[p] >= 128)
                {
                    planes[andByte] |= bit;
                    planes[xorPlane + andByte] |= bit;
                }
                else if (image.Pixels[i + 3] < 128)
                {
                    planes[andByte] |= bit;
                }
                else if (image.Pixels[i] + (2 * image.Pixels[i + 1]) + image.Pixels[i + 2] >= 512)
                {
                    planes[xorPlane + andByte] |= bit;
                }
            }
        }

        nint mask;
        fixed (byte* bits = planes)
        {
            mask = Win32.CreateBitmap(width, height * 2, 1, 1, bits);
        }
        if (mask == 0)
        {
            return 0;
        }
        try
        {
            return Win32.CreateIconIndirect(new IconInfo
            {
                HotspotX = (uint)hotspotX,
                HotspotY = (uint)hotspotY,
                Mask = mask,
            });
        }
        finally
        {
            _ = Win32.DeleteObject(mask);
        }
    }

    private static nint CreateColor(PixelBitmap image, int hotspotX, int hotspotY)
    {
        var color = image.CreateDib();
        if (color == 0)
        {
            return 0;
        }
        nint mask = 0;
        try
        {
            var maskBits = new byte[(image.Width + 15) / 16 * 2 * image.Height];
            fixed (byte* maskPointer = maskBits)
            {
                mask = Win32.CreateBitmap(image.Width, image.Height, 1, 1, maskPointer);
            }
            return mask == 0
                ? 0
                : Win32.CreateIconIndirect(new IconInfo
                {
                    HotspotX = (uint)hotspotX,
                    HotspotY = (uint)hotspotY,
                    Mask = mask,
                    Color = color,
                });
        }
        finally
        {
            if (mask != 0)
            {
                _ = Win32.DeleteObject(mask);
            }
            _ = Win32.DeleteObject(color);
        }
    }
}
