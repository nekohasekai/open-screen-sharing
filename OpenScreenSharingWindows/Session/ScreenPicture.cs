namespace Io.Nekohasekai.ScreenSharing.Session;

public enum ScreenPictureKind
{
    None,
    Previous,
    Current,
}

public enum PictureChange
{
    Reconnection,
    Resize,
    VideoStart,
}

public readonly record struct ScreenPicture(ScreenPictureKind Kind, PictureChange Change = default)
{
    public static ScreenPicture None => new(ScreenPictureKind.None);
    public static ScreenPicture Current => new(ScreenPictureKind.Current);
    public static ScreenPicture Previous(PictureChange change) => new(ScreenPictureKind.Previous, change);
}

public readonly record struct ShownPicture(ScreenPicture Picture, int Width, int Height);
