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
