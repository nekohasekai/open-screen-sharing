namespace Io.Nekohasekai.ScreenSharing.Model;

public static class Keysym
{
    public const uint BackSpace = 0xff08;
    public const uint Tab = 0xff09;
    public const uint ReturnKey = 0xff0d;
    public const uint Pause = 0xff13;
    public const uint ScrollLock = 0xff14;
    public const uint Escape = 0xff1b;
    public const uint Home = 0xff50;
    public const uint Left = 0xff51;
    public const uint Up = 0xff52;
    public const uint Right = 0xff53;
    public const uint Down = 0xff54;
    public const uint PageUp = 0xff55;
    public const uint PageDown = 0xff56;
    public const uint End = 0xff57;
    public const uint PrintScreen = 0xff61;
    public const uint Insert = 0xff63;
    public const uint Menu = 0xff67;
    public const uint Help = 0xff6a;
    public const uint NumLock = 0xff7f;
    public const uint KeypadEnter = 0xff8d;
    public const uint KeypadBegin = 0xff9d;
    public const uint KeypadMultiply = 0xffaa;
    public const uint KeypadPlus = 0xffab;
    public const uint KeypadMinus = 0xffad;
    public const uint KeypadDecimal = 0xffae;
    public const uint KeypadDivide = 0xffaf;
    public const uint KeypadEqual = 0xffbd;
    public const uint ForwardDelete = 0xffff;
    public const uint Space = 0x20;

    public const uint ShiftLeft = 0xffe1;
    public const uint ShiftRight = 0xffe2;
    public const uint ControlLeft = 0xffe3;
    public const uint ControlRight = 0xffe4;
    public const uint CapsLock = 0xffe5;
    public const uint OptionLeft = 0xffe9;
    public const uint OptionRight = 0xffea;
    public const uint CommandLeft = 0xffeb;
    public const uint CommandRight = 0xffec;

    public static uint Function(int number) =>
        0xffbeu + (uint)(Math.Clamp(number, 1, 35) - 1);

    public static uint Keypad(int digit) =>
        0xffb0u + (uint)Math.Clamp(digit, 0, 9);

    public static uint Character(int codePoint) =>
        codePoint switch
        {
            0x0a or 0x0d => ReturnKey,
            0x09 => Tab,
            0x08 or 0x7f => BackSpace,
            0x1b => Escape,
            (>= 0x20 and <= 0x7e) or (>= 0xa0 and <= 0xff) => (uint)codePoint,
            _ => 0x0100_0000u | (uint)codePoint,
        };

    // ScreensharingAgent's PostKeyEvent rejects the Unicode fallback under secure input
    // (ScreensharingAgent 756.36.5.2, macOS 27.0.1 26A434, UUID DA1CD9BA-97A1-3758-B425-00FA34B428A3,
    // sub_100027410 0x100027720..0x1000277a4; ScreensharingAgent 766.8, macOS 27.2 26B5101f,
    // UUID D8791A89-6EDB-3A0A-A720-EC3F5FB1AD4F, sub_10002749c 0x1000277ac..0x100027830).
    public static bool TypesInSecureInput(uint keysym) =>
        keysym < 0x80 || keysym is >= 0xff00 and <= 0xffff;
}
