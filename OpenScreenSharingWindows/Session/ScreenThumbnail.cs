using Windows.Graphics.Imaging;

namespace Io.Nekohasekai.ScreenSharing.Session;

public static class ScreenThumbnail
{
    private const double MaximumWidth = 1280.0;
    private const float Quality = 0.8f;

    public static async Task<byte[]?> CaptureAsync(DisplayPipeline pipeline, ScreenRenderer? renderer)
    {
        DisplayPipeline.Snapshot? snapshot = pipeline.GetShownSnapshot();
        try
        {
            if (snapshot?.Image is not { Width: > 0, Height: > 0 } image)
            {
                return null;
            }
            double scale = Math.Min(1.0, MaximumWidth / image.Width);
            int width = Math.Max(1, (int)Math.Round(image.Width * scale));
            int height = Math.Max(1, (int)Math.Round(image.Height * scale));
            PixelBitmap? bitmap = image.Framebuffer is { } framebuffer
                ? await Task.Run(() =>
                    PixelBitmap.Copy(framebuffer.BaseAddress, framebuffer.BytesPerRow, framebuffer.Width, framebuffer.Height)
                        .Resized(width, height))
                : renderer is null ? null : await renderer.ReadPixelsAsync(image, width, height);
            if (bitmap is null)
            {
                return null;
            }
            var options = new BitmapPropertySet
            {
                ["ImageQuality"] = new BitmapTypedValue(Quality, Windows.Foundation.PropertyType.Single),
            };
            return await bitmap.EncodeAsync(BitmapEncoder.JpegEncoderId, BitmapAlphaMode.Ignore, options);
        }
        finally
        {
            snapshot?.Release();
        }
    }
}
