using System.Globalization;
using System.Text;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public static unsafe class LocalKeyboard
{
    private const uint MapvkVscToVk = 1;
    private const uint DontChangeKeyboardState = 0x04;
    private const uint WmImeControl = 0x0283;
    private const nuint ImcGetConversionMode = 0x0001;
    private const nuint ImcGetOpenStatus = 0x0005;
    private const uint ImeCmodeNative = 0x0001;

    private const int ScanGrave = 0x29;
    private const int ScanIso102nd = 0x56;

    private static readonly ushort[] LetterKeyCodes =
    [
        0, 11, 8, 2, 14, 3, 5, 4, 34, 38, 40, 37, 46, 45, 31, 35, 12, 15, 1, 17, 32, 9, 13, 7, 16, 6,
    ];

    private static readonly ushort[] DigitKeyCodes =
    [
        18, 19, 20, 21, 23, 22, 26, 28, 25, 29,
    ];

    private static readonly Dictionary<int, ushort> BaseScanKeyCodes = BuildBaseScanKeyCodes();
    private static readonly Dictionary<int, ushort> ExtendedScanKeyCodes = new()
    {
        [0x1C] = 76,
        [0x1D] = 62,
        [0x20] = 74,
        [0x2E] = 73,
        [0x30] = 72,
        [0x35] = 75,
        [0x37] = 105,
        [0x38] = 61,
        [0x45] = 71,
        [0x46] = 113,
        [0x47] = 115,
        [0x48] = 126,
        [0x49] = 116,
        [0x4B] = 123,
        [0x4D] = 124,
        [0x4F] = 119,
        [0x50] = 125,
        [0x51] = 121,
        [0x52] = 114,
        [0x53] = 117,
        [0x5B] = 55,
        [0x5C] = 54,
        [0x5D] = 110,
    };
    private static readonly Dictionary<int, ushort> VirtualKeyCodes = BuildVirtualKeyCodes();

    public static bool IsCapsLockOn => (Win32.GetKeyState(Win32.VkCapital) & 1) != 0;

    public static int LayoutId => (int)((nuint)Win32.GetKeyboardLayout(0) & 0xFFFFu);

    public static MacKeyboardType KeyboardType
    {
        get
        {
            if (Win32.GetKeyboardType(0) == 7)
            {
                return MacKeyboardType.Jis;
            }
            var layout = Win32.GetKeyboardLayout(0);
            var iso102nd = Win32.MapVirtualKeyExW(Win32.MapVirtualKeyExW(ScanIso102nd, MapvkVscToVk, layout), Win32.MapvkVkToChar, layout);
            var backslash = Win32.MapVirtualKeyExW(Win32.MapVirtualKeyExW(0x2B, MapvkVscToVk, layout), Win32.MapvkVkToChar, layout);
            return iso102nd != 0 && iso102nd != backslash ? MacKeyboardType.Iso : MacKeyboardType.Ansi;
        }
    }

    public static MacKeyboardType LearnKeyboardType(MacKeyboardType current, WinKeyEvent keyEvent)
    {
        if (!keyEvent.IsExtended && keyEvent.ScanCode is 0x70 or 0x73 or 0x79 or 0x7B or 0x7D or 0x7E)
        {
            return MacKeyboardType.Jis;
        }
        if (keyEvent.VirtualKey is 0x1C or 0x1D or 0xC1)
        {
            return MacKeyboardType.Jis;
        }
        if (!keyEvent.IsExtended && keyEvent.ScanCode == ScanIso102nd)
        {
            return current == MacKeyboardType.Jis ? MacKeyboardType.Jis : MacKeyboardType.Iso;
        }
        return current;
    }

    public static bool IsInputMethodActive(nint window)
    {
        var hkl = Win32.GetKeyboardLayout(0);
        var raw = (uint)(nuint)hkl;
        var isImeLayout = Win32.ImmIsIME(hkl) ||
                          (raw & 0xF000_0000u) == 0xE000_0000u ||
                          (raw & 0x3FFu) is 0x04 or 0x11 or 0x12;
        if (!isImeLayout)
        {
            return false;
        }

        var focus = Win32.GetFocus();
        if (QueryImeNative(focus) is { } focusNative)
        {
            return focusNative;
        }
        if (window != 0 && window != focus && QueryImeNative(window) is { } windowNative)
        {
            return windowNative;
        }
        var active = Win32.GetActiveWindow();
        if (active != 0 && active != focus && active != window && QueryImeNative(active) is { } activeNative)
        {
            return activeNative;
        }
        return true;
    }

    public static MacKey? MacKeyFor(WinKeyEvent keyEvent, MacKeyboardType keyboardType, RemotePlatform platform)
    {
        var keysym = KeysymFor(keyEvent);
        var keyCode = KeyCodeFor(keyEvent, keyboardType);
        if (keyCode is null || (platform == RemotePlatform.Pc && IsPcKeysymOnly(keyEvent)))
        {
            return keysym is { } typed ? new MacKey(null, typed) : null;
        }
        return new MacKey(keyCode, keysym ?? 0);
    }

    private static bool? QueryImeNative(nint hwnd)
    {
        if (hwnd == 0)
        {
            return null;
        }
        var himc = Win32.ImmGetContext(hwnd);
        if (himc != 0)
        {
            try
            {
                if (!Win32.ImmGetOpenStatus(himc))
                {
                    return false;
                }
                if (Win32.ImmGetConversionStatus(himc, out var conversion, out _))
                {
                    return (conversion & ImeCmodeNative) != 0;
                }
                return true;
            }
            finally
            {
                Win32.ImmReleaseContext(hwnd, himc);
            }
        }

        var imeWnd = Win32.ImmGetDefaultIMEWnd(hwnd);
        if (imeWnd == 0)
        {
            return null;
        }
        if (Win32.SendMessageW(imeWnd, WmImeControl, ImcGetOpenStatus, 0) == 0)
        {
            return false;
        }
        var mode = (uint)(nuint)Win32.SendMessageW(imeWnd, WmImeControl, ImcGetConversionMode, 0);
        return (mode & ImeCmodeNative) != 0;
    }

    private static bool IsPcKeysymOnly(WinKeyEvent keyEvent) =>
        keyEvent.VirtualKey is 0x2C or 0x91 or 0x13 or 0x03 ||
        (keyEvent.IsExtended && keyEvent.ScanCode is 0x37 or 0x46) ||
        (!keyEvent.IsExtended && keyEvent.ScanCode == 0x46);

    private static uint? KeysymFor(WinKeyEvent keyEvent)
    {
        var virtualKey = keyEvent.VirtualKey;
        var scanCode = keyEvent.ScanCode;
        var isExtended = keyEvent.IsExtended;
        if (SpecialKeysym(virtualKey, scanCode, isExtended) is { } special)
        {
            return special;
        }

        var modifiers = keyEvent.Modifiers;
        var shift = modifiers.Contains(EventModifiers.Shift);
        var control = modifiers.Contains(EventModifiers.Control);
        var win = modifiers.Contains(EventModifiers.Command);
        var hkl = Win32.GetKeyboardLayout(0);
        var mappedScan = scanCode > 0 ? (uint)scanCode : Win32.MapVirtualKeyExW((uint)virtualKey, 0, hkl);
        if (isExtended)
        {
            mappedScan |= 0xE000u;
        }

        var baseText = TranslateKeyText((uint)virtualKey, mappedScan, shift: false, altGr: false, hkl);
        var isAltGr = (keyEvent.IsAltGr || (control && modifiers.Contains(EventModifiers.Option))) && !win;
        string text;
        if ((control && !isAltGr) || win)
        {
            if (shift)
            {
                var shifted = TranslateKeyText((uint)virtualKey, mappedScan, shift: true, altGr: false, hkl);
                text = IsPrintable(shifted) ? shifted.ToUpperInvariant() : baseText.ToUpperInvariant();
            }
            else
            {
                text = baseText.ToLowerInvariant();
            }
        }
        else
        {
            var typed = TranslateKeyText((uint)virtualKey, mappedScan, shift, isAltGr, hkl);
            if (!IsPrintable(typed) && isAltGr)
            {
                typed = TranslateKeyText((uint)virtualKey, mappedScan, shift, altGr: false, hkl);
            }
            text = IsPrintable(typed) ? typed : baseText;
            if (IsSingleRune(text, out var rune) && Rune.IsLetter(rune))
            {
                var cased = shift != keyEvent.CapsLock
                    ? text.ToUpper(CultureInfo.CurrentCulture)
                    : text.ToLower(CultureInfo.CurrentCulture);
                if (IsSingleRune(cased, out _))
                {
                    text = cased;
                }
            }
        }

        return Rune.TryGetRuneAt(text, 0, out var first) ? Keysym.Character(first.Value) : null;
    }

    private static uint? SpecialKeysym(int virtualKey, int scanCode, bool isExtended)
    {
        var side = WinKeyHook.ModifierOf(virtualKey, scanCode, isExtended);
        if (side != WinModifiers.None)
        {
            return side switch
            {
                WinModifiers.LeftShift => Keysym.ShiftLeft,
                WinModifiers.RightShift => Keysym.ShiftRight,
                WinModifiers.LeftControl => Keysym.ControlLeft,
                WinModifiers.RightControl => Keysym.ControlRight,
                WinModifiers.LeftAlt => Keysym.OptionLeft,
                WinModifiers.RightAlt => Keysym.OptionRight,
                WinModifiers.LeftWin => Keysym.CommandLeft,
                _ => Keysym.CommandRight,
            };
        }

        var keypad = !isExtended;
        switch (virtualKey)
        {
            case 0x08: return Keysym.BackSpace;
            case 0x09: return Keysym.Tab;
            case 0x0C: return Keysym.KeypadBegin;
            case 0x0D: return isExtended ? Keysym.KeypadEnter : Keysym.ReturnKey;
            case 0x03:
            case 0x13: return Keysym.Pause;
            case 0x1B: return Keysym.Escape;
            case 0x20: return Keysym.Space;
            case 0x21: return keypad && scanCode == 0x49 ? Keysym.Keypad(9) : Keysym.PageUp;
            case 0x22: return keypad && scanCode == 0x51 ? Keysym.Keypad(3) : Keysym.PageDown;
            case 0x23: return keypad && scanCode == 0x4F ? Keysym.Keypad(1) : Keysym.End;
            case 0x24: return keypad && scanCode == 0x47 ? Keysym.Keypad(7) : Keysym.Home;
            case 0x25: return keypad && scanCode == 0x4B ? Keysym.Keypad(4) : Keysym.Left;
            case 0x26: return keypad && scanCode == 0x48 ? Keysym.Keypad(8) : Keysym.Up;
            case 0x27: return keypad && scanCode == 0x4D ? Keysym.Keypad(6) : Keysym.Right;
            case 0x28: return keypad && scanCode == 0x50 ? Keysym.Keypad(2) : Keysym.Down;
            case 0x2C: return Keysym.PrintScreen;
            case 0x2D: return keypad && scanCode == 0x52 ? Keysym.Keypad(0) : Keysym.Insert;
            case 0x2E: return keypad && scanCode == 0x53 ? Keysym.KeypadDecimal : Keysym.ForwardDelete;
            case 0x2F: return Keysym.Help;
            case 0x5D: return Keysym.Menu;
            case >= 0x60 and <= 0x69: return Keysym.Keypad(virtualKey - 0x60);
            case 0x6A: return Keysym.KeypadMultiply;
            case 0x6B: return Keysym.KeypadPlus;
            case 0x6D: return Keysym.KeypadMinus;
            case 0x6E: return Keysym.KeypadDecimal;
            case 0x6F: return Keysym.KeypadDivide;
            case >= 0x70 and <= 0x87: return Keysym.Function(virtualKey - 0x70 + 1);
            case 0x90: return Keysym.NumLock;
            case 0x91: return Keysym.ScrollLock;
            case 0x92: return Keysym.KeypadEqual;
        }
        return keypad && scanCode == 0x59 ? Keysym.KeypadEqual : null;
    }

    private static ushort? KeyCodeFor(WinKeyEvent keyEvent, MacKeyboardType keyboardType)
    {
        var virtualKey = keyEvent.VirtualKey;
        var scanCode = keyEvent.ScanCode;
        var isExtended = keyEvent.IsExtended;
        if (scanCode == 0x45)
        {
            if (isExtended || virtualKey == 0x90)
            {
                return 71;
            }
            if (virtualKey is 0x13 or 0x03)
            {
                return 113;
            }
        }

        ushort graveCode = keyboardType == MacKeyboardType.Iso ? (ushort)10 : (ushort)50;
        ushort iso102ndCode = keyboardType == MacKeyboardType.Iso ? (ushort)50 : (ushort)10;
        if (scanCode > 0)
        {
            if (isExtended)
            {
                if (ExtendedScanKeyCodes.TryGetValue(scanCode, out var extendedCode))
                {
                    return extendedCode;
                }
            }
            else if (scanCode == ScanGrave)
            {
                return graveCode;
            }
            else if (scanCode == ScanIso102nd)
            {
                return iso102ndCode;
            }
            else if (BaseScanKeyCodes.TryGetValue(scanCode, out var baseCode))
            {
                return baseCode;
            }
        }

        return virtualKey switch
        {
            0xC0 => graveCode,
            0xE2 => keyboardType == MacKeyboardType.Jis ? (ushort)94 : iso102ndCode,
            _ => VirtualKeyCodes.TryGetValue(virtualKey, out var code) ? code : null,
        };
    }

    private static string TranslateKeyText(uint virtualKey, uint scanCode, bool shift, bool altGr, nint hkl)
    {
        var state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        if (shift)
        {
            state[0x10] = 0x80;
            state[0xA0] = 0x80;
        }
        if (altGr)
        {
            state[0x11] = 0x80;
            state[0x12] = 0x80;
            state[0xA2] = 0x80;
            state[0xA5] = 0x80;
        }

        var chars = stackalloc char[8];
        var count = Win32.ToUnicodeEx(virtualKey, scanCode, state, chars, 8, DontChangeKeyboardState, hkl);
        return count == 0 ? "" : new string(chars, 0, Math.Min(Math.Abs(count), 8));
    }

    private static bool IsPrintable(string text) =>
        Rune.TryGetRuneAt(text, 0, out var rune) && rune.Value >= 0x20 && rune.Value != 0x7f;

    private static bool IsSingleRune(string text, out Rune rune) =>
        Rune.TryGetRuneAt(text, 0, out rune) && rune.Utf16SequenceLength == text.Length;

    private static Dictionary<int, ushort> BuildBaseScanKeyCodes()
    {
        var table = new Dictionary<int, ushort>();
        ReadOnlySpan<int> letterScans =
        [
            0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32,
            0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C,
        ];
        for (var i = 0; i < letterScans.Length; i++)
        {
            table[letterScans[i]] = LetterKeyCodes[i];
        }
        for (var i = 0; i < DigitKeyCodes.Length; i++)
        {
            table[0x02 + i] = DigitKeyCodes[i];
        }

        ReadOnlySpan<(int Scan, ushort Code)> others =
        [
            (0x01, 53), (0x0C, 27), (0x0D, 24), (0x0E, 51), (0x0F, 48), (0x1A, 33), (0x1B, 30), (0x1C, 36),
            (0x1D, 59), (0x27, 41), (0x28, 39), (0x2A, 56), (0x2B, 42), (0x33, 43), (0x34, 47), (0x35, 44),
            (0x36, 60), (0x37, 67), (0x38, 58), (0x39, 49), (0x3A, 57), (0x3B, 122), (0x3C, 120), (0x3D, 99),
            (0x3E, 118), (0x3F, 96), (0x40, 97), (0x41, 98), (0x42, 100), (0x43, 101), (0x44, 109), (0x45, 71),
            (0x46, 107), (0x47, 89), (0x48, 91), (0x49, 92), (0x4A, 78), (0x4B, 86), (0x4C, 87), (0x4D, 88),
            (0x4E, 69), (0x4F, 83), (0x50, 84), (0x51, 85), (0x52, 82), (0x53, 65), (0x57, 103), (0x58, 111),
            (0x59, 81), (0x64, 105), (0x65, 107), (0x66, 113), (0x67, 106), (0x68, 64), (0x69, 79), (0x6A, 80),
            (0x6B, 90), (0x70, 104), (0x73, 94), (0x79, 104), (0x7B, 102), (0x7D, 93), (0x7E, 95),
        ];
        foreach (var (scan, code) in others)
        {
            table[scan] = code;
        }
        return table;
    }

    private static Dictionary<int, ushort> BuildVirtualKeyCodes()
    {
        var table = new Dictionary<int, ushort>();
        for (var i = 0; i < LetterKeyCodes.Length; i++)
        {
            table['A' + i] = LetterKeyCodes[i];
        }
        for (var i = 0; i < 9; i++)
        {
            table['1' + i] = DigitKeyCodes[i];
        }
        table['0'] = DigitKeyCodes[9];
        for (var i = 0; i < MacKey.FunctionKeyCodes.Length; i++)
        {
            table[0x70 + i] = MacKey.FunctionKeyCodes[i];
        }
        ReadOnlySpan<ushort> numpad = [82, 83, 84, 85, 86, 87, 88, 89, 91, 92];
        for (var i = 0; i < numpad.Length; i++)
        {
            table[0x60 + i] = numpad[i];
        }

        ReadOnlySpan<(int VirtualKey, ushort Code)> others =
        [
            (0x08, 51), (0x09, 48), (0x0D, 36), (0x10, 56), (0x11, 59), (0x12, 58), (0x13, 113), (0x15, 104),
            (0x1B, 53), (0x1C, 104), (0x1D, 102), (0x20, 49), (0x21, 116), (0x22, 121), (0x23, 119), (0x24, 115),
            (0x25, 123), (0x26, 126), (0x27, 124), (0x28, 125), (0x2C, 105), (0x2D, 114), (0x2E, 117), (0x2F, 114),
            (0x5B, 55), (0x5C, 54), (0x5D, 110), (0x6A, 67), (0x6B, 69), (0x6C, 95), (0x6D, 78), (0x6E, 65),
            (0x6F, 75), (0x90, 71), (0x91, 107), (0x92, 81), (0xA0, 56), (0xA1, 60), (0xA2, 59), (0xA3, 62),
            (0xA4, 58), (0xA5, 61), (0xAD, 74), (0xAE, 73), (0xAF, 72), (0xBA, 41), (0xBB, 24), (0xBC, 43),
            (0xBD, 27), (0xBE, 47), (0xBF, 44), (0xDB, 33), (0xDC, 42), (0xDD, 30), (0xDE, 39), (0xC1, 94),
        ];
        foreach (var (virtualKey, code) in others)
        {
            table[virtualKey] = code;
        }
        return table;
    }
}
