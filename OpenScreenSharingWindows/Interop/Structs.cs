using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct NativePoint
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeMsg
{
    public nint Hwnd;
    public uint Message;
    public nuint WParam;
    public nint LParam;
    public uint Time;
    public NativePoint Point;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MinMaxInfo
{
    public NativePoint Reserved;
    public NativePoint MaxSize;
    public NativePoint MaxPosition;
    public NativePoint MinTrackSize;
    public NativePoint MaxTrackSize;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MonitorInfoEx
{
    public uint Size;
    public NativeRect Monitor;
    public NativeRect Work;
    public uint Flags;
    public fixed char DeviceName[32];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DisplayDevice
{
    public uint Size;
    public fixed char DeviceName[32];
    public fixed char DeviceString[128];
    public uint StateFlags;
    public fixed char DeviceId[128];
    public fixed char DeviceKey[128];
}

[StructLayout(LayoutKind.Explicit, Size = 220)]
internal struct DevMode
{
    [FieldOffset(68)] public ushort Size;
    [FieldOffset(184)] public uint DisplayFrequency;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PowerBroadcastSetting
{
    public Guid PowerSetting;
    public uint DataLength;
    public byte Data;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KbdLlHookStruct
{
    public uint VkCode;
    public uint ScanCode;
    public uint Flags;
    public uint Time;
    public nuint ExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MouseInput
{
    public int Dx;
    public int Dy;
    public uint MouseData;
    public uint Flags;
    public uint Time;
    public nuint ExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KeybdInput
{
    public ushort VirtualKey;
    public ushort ScanCode;
    public uint Flags;
    public uint Time;
    public nuint ExtraInfo;
}

[StructLayout(LayoutKind.Explicit)]
internal struct InputUnion
{
    [FieldOffset(0)] public MouseInput Mouse;
    [FieldOffset(0)] public KeybdInput Keyboard;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeInput
{
    public uint Type;
    public InputUnion Union;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RawInputDevice
{
    public ushort UsagePage;
    public ushort Usage;
    public uint Flags;
    public nint Target;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RawInputHeader
{
    public uint Type;
    public uint Size;
    public nint Device;
    public nuint WParam;
}

[StructLayout(LayoutKind.Explicit)]
internal struct RawMouse
{
    [FieldOffset(0)] public ushort Flags;
    [FieldOffset(4)] public uint Buttons;
    [FieldOffset(4)] public ushort ButtonFlags;
    [FieldOffset(6)] public ushort ButtonData;
    [FieldOffset(8)] public uint RawButtons;
    [FieldOffset(12)] public int LastX;
    [FieldOffset(16)] public int LastY;
    [FieldOffset(20)] public uint ExtraInformation;
}

[StructLayout(LayoutKind.Sequential)]
internal struct IconInfo
{
    public int IsIcon;
    public uint HotspotX;
    public uint HotspotY;
    public nint Mask;
    public nint Color;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BitmapInfoHeader
{
    public uint Size;
    public int Width;
    public int Height;
    public ushort Planes;
    public ushort BitCount;
    public uint Compression;
    public uint SizeImage;
    public int XPelsPerMeter;
    public int YPelsPerMeter;
    public uint ColorsUsed;
    public uint ColorsImportant;

    public static BitmapInfoHeader TopDown32(int width, int height) => new()
    {
        Size = (uint)sizeof(BitmapInfoHeader),
        Width = width,
        Height = -height,
        Planes = 1,
        BitCount = 32,
        Compression = Win32.BiRgb,
    };
}

[StructLayout(LayoutKind.Sequential)]
internal struct BitmapObject
{
    public int Type;
    public int Width;
    public int Height;
    public int WidthBytes;
    public ushort Planes;
    public ushort BitsPixel;
    public nint Bits;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FormatEtc
{
    public ushort Format;
    public nint TargetDevice;
    public uint Aspect;
    public int Index;
    public uint Tymed;
}

[StructLayout(LayoutKind.Sequential)]
internal struct StgMedium
{
    public uint Tymed;
    public nint Handle;
    public nint UnknownForRelease;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ShDragImage
{
    public int Width;
    public int Height;
    public int OffsetX;
    public int OffsetY;
    public nint Bitmap;
    public uint ColorKey;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ShFileInfo
{
    public nint Icon;
    public int IconIndex;
    public uint Attributes;
    public fixed char DisplayName[260];
    public fixed char TypeName[80];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DataBlob
{
    public uint Size;
    public byte* Data;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct PropertyKey(Guid formatId, uint propertyId)
{
    public readonly Guid FormatId = formatId;
    public readonly uint PropertyId = propertyId;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public nint Pointer;
}
