using Io.Nekohasekai.ScreenSharing.Interop;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public enum StandardCursorKind
{
    Arrow,
    ContextualMenu,
    PointingHand,
    OpenHand,
    ClosedHand,
    DragLink,
    DragCopy,
    OperationNotAllowed,
    IBeam,
    VerticalIBeam,
    Crosshair,
    ZoomIn,
    ZoomOut,
    Resize,
}

[Flags]
public enum ResizeDirections : byte
{
    None = 0,
    Up = 1 << 0,
    Down = 1 << 1,
    Left = 1 << 2,
    Right = 1 << 3,
    UpLeft = 1 << 4,
    UpRight = 1 << 5,
    DownLeft = 1 << 6,
    DownRight = 1 << 7,
}

public readonly record struct StandardCursor(StandardCursorKind Kind, ResizeDirections Directions = ResizeDirections.None)
{
    private const int SmCxCursor = 13;

    public static StandardCursor Arrow => new(StandardCursorKind.Arrow);
    public static StandardCursor ContextualMenu => new(StandardCursorKind.ContextualMenu);
    public static StandardCursor PointingHand => new(StandardCursorKind.PointingHand);
    public static StandardCursor OpenHand => new(StandardCursorKind.OpenHand);
    public static StandardCursor ClosedHand => new(StandardCursorKind.ClosedHand);
    public static StandardCursor DragLink => new(StandardCursorKind.DragLink);
    public static StandardCursor DragCopy => new(StandardCursorKind.DragCopy);
    public static StandardCursor OperationNotAllowed => new(StandardCursorKind.OperationNotAllowed);
    public static StandardCursor IBeam => new(StandardCursorKind.IBeam);
    public static StandardCursor VerticalIBeam => new(StandardCursorKind.VerticalIBeam);
    public static StandardCursor Crosshair => new(StandardCursorKind.Crosshair);
    public static StandardCursor ZoomIn => new(StandardCursorKind.ZoomIn);
    public static StandardCursor ZoomOut => new(StandardCursorKind.ZoomOut);
    public static StandardCursor Resize(ResizeDirections directions) => new(StandardCursorKind.Resize, directions);

    // Cursor images the Mac sends for the AppKit cursors of macOS 27.0.1 26A434: ScreensharingAgent passes the
    // CGSGetGlobalCursorData image and hotspot to screensharingd unscaled (ScreensharingAgent 756.36.5.2,
    // UUID DA1CD9BA-97A1-3758-B425-00FA34B428A3, sub_100029818 0x100029860..0x10002991c).
    private static readonly Dictionary<ulong, StandardCursor> Known = new()
    {
        [0x550c_f3e1_2f82_e290UL] = Arrow,
        [0xa1d0_4e5d_7b36_38c1UL] = ContextualMenu,
        [0x794a_89c5_f925_811dUL] = PointingHand,
        [0x5064_4df7_03aa_9698UL] = OpenHand,
        [0xbee3_f9de_b429_0ac6UL] = ClosedHand,
        [0xc45e_03a9_8e56_c597UL] = DragLink,
        [0x404d_0f11_c243_6172UL] = DragCopy,
        [0x95ad_88c4_cc9e_3d42UL] = OperationNotAllowed,
        [0x892a_7ece_621a_c8c5UL] = IBeam,
        [0x9ae3_c16e_5e50_bde8UL] = VerticalIBeam,
        [0xbb6e_1a08_616b_a322UL] = Crosshair,
        [0x099f_7efb_ca83_ccbaUL] = ZoomIn,
        [0x1343_3771_90e9_03aaUL] = ZoomOut,
        [0xd39b_94f8_38be_4e58UL] = Resize(ResizeDirections.Left),
        [0x42d8_bbc7_a95a_09caUL] = Resize(ResizeDirections.Right),
        [0x95e8_7116_9704_c06dUL] = Resize(ResizeDirections.Left | ResizeDirections.Right),
        [0xc462_9ef7_e72b_4692UL] = Resize(ResizeDirections.Up),
        [0xddef_b65d_0e8d_7aa3UL] = Resize(ResizeDirections.Down),
        [0x99fa_f011_b1d1_672aUL] = Resize(ResizeDirections.Up | ResizeDirections.Down),
        [0xc272_dbe8_fb06_c3b0UL] = Resize(ResizeDirections.Up | ResizeDirections.Down),
        [0x8d1c_c66a_b524_f521UL] = Resize(ResizeDirections.Up),
        [0x2168_3648_e46f_acfcUL] = Resize(ResizeDirections.Down),
        [0xbf87_b07e_efdd_81bfUL] = Resize(ResizeDirections.Left | ResizeDirections.Right),
        [0x96f9_141f_df6a_48f0UL] = Resize(ResizeDirections.Left),
        [0x248f_9773_6835_ac0dUL] = Resize(ResizeDirections.Right),
        [0x36a3_3a21_5de7_2d90UL] = Resize(ResizeDirections.UpLeft | ResizeDirections.DownRight),
        [0xe533_934d_212c_e831UL] = Resize(ResizeDirections.UpLeft),
        [0x1427_a75f_c243_7d9aUL] = Resize(ResizeDirections.DownRight),
        [0x8c24_bd91_dffa_9649UL] = Resize(ResizeDirections.UpRight | ResizeDirections.DownLeft),
        [0x5764_40b0_b8e8_5e5bUL] = Resize(ResizeDirections.UpRight),
        [0x1653_1b30_a60c_ab6bUL] = Resize(ResizeDirections.DownLeft),
        [0x355b_7cb0_1599_7adcUL] = Resize(ResizeDirections.UpLeft | ResizeDirections.DownRight),
        [0x6f4f_0072_c53c_6f0aUL] = Resize(ResizeDirections.UpLeft | ResizeDirections.DownRight),
        [0xd739_435c_b04b_b4c2UL] = Resize(ResizeDirections.UpRight | ResizeDirections.DownLeft),
        [0x7659_61df_f520_bfd4UL] = Resize(ResizeDirections.UpRight | ResizeDirections.DownLeft),
        // RDP pointer updates from Windows 11 26200 for the IDC_* cursors at desktop scale 200.
        [0xb2f7_1b96_3f1e_d1e4UL] = Arrow,
        [0x067a_adb2_834f_6e3bUL] = IBeam,
        [0xc5c5_8c55_5943_12a3UL] = Crosshair,
        [0x0813_db11_b868_f101UL] = PointingHand,
        [0xa196_06bd_3c41_0ec1UL] = OperationNotAllowed,
        [0x8898_abd5_9d4e_c795UL] = Resize(ResizeDirections.UpLeft | ResizeDirections.DownRight),
        [0x0155_8509_6f91_42ddUL] = Resize(ResizeDirections.UpRight | ResizeDirections.DownLeft),
        [0xca86_7364_a1e8_0c4cUL] = Resize(ResizeDirections.Left | ResizeDirections.Right),
        [0x42df_45dc_09d5_4621UL] = Resize(ResizeDirections.Up | ResizeDirections.Down),
        [0x5047_ed4a_7be5_e306UL] = Resize(ResizeDirections.Up | ResizeDirections.Down | ResizeDirections.Left | ResizeDirections.Right),
    };

    public static ulong? Fingerprint(int width, int height, int hotspotX, int hotspotY, ReadOnlySpan<byte> pixels)
    {
        if (width <= 0 || height <= 0 || pixels.Length < width * height * 4)
        {
            return null;
        }

        ulong hash = 0xcbf2_9ce4_8422_2325UL;
        static void Mix(ref ulong h, byte b)
        {
            h ^= b;
            h = unchecked(h * 0x100_0000_01b3UL);
        }

        ReadOnlySpan<int> header = [width, height, hotspotX, hotspotY];
        foreach (int value in header)
        {
            Mix(ref hash, unchecked((byte)value));
            Mix(ref hash, unchecked((byte)(value >> 8)));
        }

        int byteCount = width * height * 4;
        for (int offset = 0; offset < byteCount; offset += 4)
        {
            byte alpha = pixels[offset + 3];
            Mix(ref hash, alpha);
            if (alpha == 255)
            {
                int luminance = pixels[offset] + 2 * pixels[offset + 1] + pixels[offset + 2];
                Mix(ref hash, luminance >= 512 ? (byte)1 : (byte)0);
            }
        }
        return hash;
    }

    public static StandardCursor? FromFingerprint(ulong fingerprint) =>
        Known.TryGetValue(fingerprint, out StandardCursor cursor) ? cursor : null;

    private int? SystemCursorId => Kind switch
    {
        StandardCursorKind.Arrow => (int)Win32.IdcArrow,
        StandardCursorKind.IBeam => 32513,
        StandardCursorKind.Crosshair => 32515,
        StandardCursorKind.PointingHand => (int)Win32.IdcHand,
        StandardCursorKind.OperationNotAllowed => 32648,
        StandardCursorKind.Resize => ResizeCursorId(Directions),
        _ => null,
    };

    private static int ResizeCursorId(ResizeDirections directions)
    {
        var vertical = (directions & (ResizeDirections.Up | ResizeDirections.Down)) != 0;
        var horizontal = (directions & (ResizeDirections.Left | ResizeDirections.Right)) != 0;
        var nwse = (directions & (ResizeDirections.UpLeft | ResizeDirections.DownRight)) != 0;
        var nesw = (directions & (ResizeDirections.UpRight | ResizeDirections.DownLeft)) != 0;
        return (vertical, horizontal, nwse, nesw) switch
        {
            (true, true, _, _) => 32646,
            (_, _, true, false) => 32642,
            (_, _, false, true) => 32643,
            (false, true, _, _) => 32644,
            (true, false, _, _) => 32645,
            _ => 32646,
        };
    }

    public unsafe CursorShape? SystemShape(double backingScale)
    {
        if (SystemCursorId is not { } id)
        {
            return null;
        }
        var size = Win32.GetSystemMetricsForDpi(SmCxCursor, (uint)Math.Round(96 * backingScale));
        var cursor = size > 0 ? Win32.LoadImageW(0, id, Win32.ImageCursor, size, size, Win32.LrShared) : 0;
        if (cursor == 0 || !Win32.GetIconInfo(cursor, out var icon))
        {
            return null;
        }
        if (icon.Mask != 0)
        {
            _ = Win32.DeleteObject(icon.Mask);
        }
        if (icon.Color != 0)
        {
            _ = Win32.DeleteObject(icon.Color);
        }

        var dc = Win32.CreateCompatibleDC(0);
        if (dc == 0)
        {
            return null;
        }
        try
        {
            var header = BitmapInfoHeader.TopDown32(size, size);
            void* bits;
            var dib = Win32.CreateDIBSection(dc, &header, Win32.DibRgbColors, &bits, 0, 0);
            if (dib == 0)
            {
                return null;
            }
            try
            {
                var previous = Win32.SelectObject(dc, dib);
                var canvas = new Span<byte>(bits, size * size * 4);
                canvas.Clear();
                _ = Win32.DrawIconEx(dc, 0, 0, cursor, size, size, 0, 0, Win32.DiNormal);
                var onBlack = canvas.ToArray();
                canvas.Fill(255);
                _ = Win32.DrawIconEx(dc, 0, 0, cursor, size, size, 0, 0, Win32.DiNormal);
                _ = Win32.SelectObject(dc, previous);

                var pixels = new byte[canvas.Length];
                var inversion = new byte[size * size];
                var inverts = false;
                for (int i = 0, p = 0; i < canvas.Length; i += 4, p++)
                {
                    if (canvas[i] < onBlack[i] && canvas[i + 1] < onBlack[i + 1] && canvas[i + 2] < onBlack[i + 2])
                    {
                        inversion[p] = 255;
                        inverts = true;
                        continue;
                    }
                    var coverage = 765 - (canvas[i] - onBlack[i]) - (canvas[i + 1] - onBlack[i + 1]) - (canvas[i + 2] - onBlack[i + 2]);
                    pixels[i] = onBlack[i];
                    pixels[i + 1] = onBlack[i + 1];
                    pixels[i + 2] = onBlack[i + 2];
                    pixels[i + 3] = (byte)Math.Clamp(coverage / 3, 0, 255);
                }

                return new CursorShape(
                    new PixelBitmap(size, size, pixels),
                    new Point(icon.HotspotX / backingScale, icon.HotspotY / backingScale),
                    this,
                    inverts ? new PixelBitmap(size, size, inversion, bytesPerPixel: 1) : null,
                    backingScale);
            }
            finally
            {
                _ = Win32.DeleteObject(dib);
            }
        }
        finally
        {
            _ = Win32.DeleteDC(dc);
        }
    }
}
