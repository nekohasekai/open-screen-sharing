namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed record RemoteDragOffer(
    IReadOnlyList<RemoteDragItem> Items,
    PixelBitmap? Image);
