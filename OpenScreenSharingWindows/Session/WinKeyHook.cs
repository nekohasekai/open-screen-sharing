using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

[Flags]
internal enum WinModifiers
{
    None = 0,
    LeftShift = 1 << 0,
    RightShift = 1 << 1,
    LeftControl = 1 << 2,
    RightControl = 1 << 3,
    LeftAlt = 1 << 4,
    RightAlt = 1 << 5,
    LeftWin = 1 << 6,
    RightWin = 1 << 7,
    Shift = LeftShift | RightShift,
    Control = LeftControl | RightControl,
    Alt = LeftAlt | RightAlt,
    Win = LeftWin | RightWin,
}

public readonly record struct WinKeyEvent(
    int VirtualKey,
    int ScanCode,
    bool IsExtended,
    bool IsKeyDown,
    EventModifiers Modifiers,
    bool CapsLock,
    bool IsAltGr = false)
{
    public bool IsModifier => WinKeyHook.ModifierOf(VirtualKey, ScanCode, IsExtended) != WinModifiers.None;

    public int PhysicalKey => (ScanCode > 0 ? ScanCode : (1 << 24) | VirtualKey) | (IsExtended ? 0x10000 : 0);
}

public sealed class WinKeyTarget(nint window, Action<WinKeyEvent> handler, bool capturesSystemHotKeys = false)
{
    public nint Window { get; } = window;
    public Action<WinKeyEvent> Handler { get; } = handler;
    public bool CapturesSystemHotKeys { get; } = capturesSystemHotKeys;
}

public static unsafe class WinKeyHook
{
    private const int WhKeyboardLl = 13;
    private const uint WmCapture = 0x8000;
    private const uint WmRelease = 0x8001;

    private const uint LlkhfExtended = 0x01;
    private const uint LlkhfInjected = 0x10;
    private const uint LlkhfUp = 0x80;

    private const uint InputKeyboard = 1;
    private const uint KeyEventFExtendedKey = 0x0001;
    private const uint KeyEventFKeyUp = 0x0002;

    private const int VkTab = 0x09;
    private const int VkSpace = 0x20;
    private const int AltGrLeftControlScanCode = 0x21D;

    private readonly record struct InterceptedKey(
        WinKeyTarget Owner,
        int VirtualKey,
        int ScanCode,
        bool IsExtended,
        WinModifiers Modifier);

    private static readonly Lock Gate = new();
    private static readonly Dictionary<int, InterceptedKey> Intercepted = [];

    private static WinKeyTarget? _target;
    private static HashSet<nint> _fullScreenWindows = [];
    private static bool _pointerUsed;
    private static uint _threadId;

    private static nint _hook;
    private static WinModifiers _modifiers;
    private static WinModifiers _handedOffModifiers;
    private static WinModifiers _switchChord;
    private static bool _switchSpoiled;
    private static bool _altGr;
    private static bool _capsLock;
    private static bool _capsDown;

    public static void Capture(WinKeyTarget target)
    {
        lock (Gate)
        {
            if (_target == target)
            {
                return;
            }
            Volatile.Write(ref _target, target);
            Post(WmCapture, LocalKeyboard.IsCapsLockOn ? 1u : 0u);
        }
    }

    public static void Release(WinKeyTarget target)
    {
        lock (Gate)
        {
            if (_target != target)
            {
                return;
            }
            Volatile.Write(ref _target, null);
            Post(WmRelease, 0);
        }
    }

    public static void SetFullScreen(nint window, bool isFullScreen)
    {
        if (window == 0)
        {
            return;
        }
        lock (Gate)
        {
            var current = _fullScreenWindows;
            if (current.Contains(window) == isFullScreen)
            {
                return;
            }
            var next = new HashSet<nint>(current);
            if (isFullScreen)
            {
                next.Add(window);
            }
            else
            {
                next.Remove(window);
            }
            Volatile.Write(ref _fullScreenWindows, next);
        }
    }

    public static void NotifyPointerInput()
    {
        Volatile.Write(ref _pointerUsed, true);
    }

    internal static WinModifiers ModifierOf(int virtualKey, int scanCode, bool isExtended) =>
        virtualKey switch
        {
            0xA0 => WinModifiers.LeftShift,
            0xA1 => WinModifiers.RightShift,
            0x10 => scanCode == 0x36 ? WinModifiers.RightShift : WinModifiers.LeftShift,
            0xA2 => WinModifiers.LeftControl,
            0xA3 => WinModifiers.RightControl,
            0x11 => isExtended ? WinModifiers.RightControl : WinModifiers.LeftControl,
            0xA4 => WinModifiers.LeftAlt,
            0xA5 => WinModifiers.RightAlt,
            0x12 => isExtended ? WinModifiers.RightAlt : WinModifiers.LeftAlt,
            0x5B => WinModifiers.LeftWin,
            0x5C => WinModifiers.RightWin,
            _ => WinModifiers.None,
        };

    private static void Post(uint message, nuint wParam)
    {
        if (_threadId == 0)
        {
            var started = new ManualResetEventSlim();
            new Thread(() => Pump(started))
            {
                Name = "WinKeyHook",
                IsBackground = true,
                Priority = ThreadPriority.Highest,
            }.Start();
            started.Wait();
        }
        Win32.PostThreadMessageW(_threadId, message, wParam, 0);
    }

    private static void Pump(ManualResetEventSlim started)
    {
        Win32.PeekMessageW(out _, 0, 0, 0, 0);
        _threadId = Win32.GetCurrentThreadId();
        started.Set();

        while (Win32.GetMessageW(out var message, 0, 0, 0) > 0)
        {
            switch (message.Message)
            {
                case WmCapture:
                    _capsLock = message.WParam != 0;
                    if (_hook == 0)
                    {
                        _modifiers = PressedModifiers();
                        _handedOffModifiers = WinModifiers.None;
                        _switchChord = WinModifiers.None;
                        _switchSpoiled = _modifiers != WinModifiers.None;
                        _altGr = false;
                        Volatile.Write(ref _pointerUsed, false);
                        _capsDown = Win32.GetAsyncKeyState(Win32.VkCapital) < 0;
                        _hook = Win32.SetWindowsHookExW(WhKeyboardLl, &HookCallback, Win32.GetModuleHandleW(null), 0);
                    }
                    break;
                case WmRelease:
                    if (_hook != 0)
                    {
                        Win32.UnhookWindowsHookEx(_hook);
                        _hook = 0;
                    }
                    Intercepted.Clear();
                    _handedOffModifiers = WinModifiers.None;
                    _switchChord = WinModifiers.None;
                    _switchSpoiled = false;
                    _altGr = false;
                    break;
            }
        }
    }

    private static WinModifiers PressedModifiers()
    {
        var modifiers = WinModifiers.None;
        ReadOnlySpan<int> sidedModifierKeys = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C];
        foreach (var virtualKey in sidedModifierKeys)
        {
            if (Win32.GetAsyncKeyState(virtualKey) < 0)
            {
                modifiers |= ModifierOf(virtualKey, 0, false);
            }
        }
        return modifiers;
    }

    private static EventModifiers EventModifiersOf(WinModifiers modifiers)
    {
        var result = EventModifiers.None;
        if ((modifiers & WinModifiers.Shift) != 0) result |= EventModifiers.Shift;
        if ((modifiers & WinModifiers.Control) != 0) result |= EventModifiers.Control;
        if ((modifiers & WinModifiers.Alt) != 0) result |= EventModifiers.Option;
        if ((modifiers & WinModifiers.Win) != 0) result |= EventModifiers.Command;
        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint HookCallback(int nCode, nuint wParam, nint lParam)
    {
        if (nCode >= 0 && Intercepts((KbdLlHookStruct*)lParam))
        {
            return 1;
        }
        return Win32.CallNextHookEx(0, nCode, wParam, lParam);
    }

    private static bool Intercepts(KbdLlHookStruct* info)
    {
        var virtualKey = (int)info->VkCode;
        var scanCode = (int)info->ScanCode;
        if ((info->Flags & LlkhfInjected) != 0)
        {
            return false;
        }
        var isExtended = (info->Flags & LlkhfExtended) != 0;
        var isKeyDown = (info->Flags & LlkhfUp) == 0;
        if (scanCode == AltGrLeftControlScanCode)
        {
            _altGr = isKeyDown;
            return false;
        }

        var previousModifiers = _modifiers;
        var modifier = ModifierOf(virtualKey, scanCode, isExtended);
        _modifiers = isKeyDown ? _modifiers | modifier : _modifiers & ~modifier;
        if (!isKeyDown && modifier != WinModifiers.None)
        {
            _handedOffModifiers &= ~modifier;
            if (modifier == WinModifiers.RightAlt)
            {
                _altGr = false;
            }
        }
        if (virtualKey == Win32.VkCapital)
        {
            if (isKeyDown && !_capsDown)
            {
                _capsLock = !_capsLock;
            }
            _capsDown = isKeyDown;
        }

        var isAltGr = _altGr && (_modifiers & WinModifiers.RightAlt) != 0;
        var keyEvent = new WinKeyEvent(virtualKey, scanCode, isExtended, isKeyDown, EventModifiersOf(_modifiers), _capsLock, isAltGr);
        var id = keyEvent.PhysicalKey;
        if (!isKeyDown)
        {
            var removed = Intercepted.Remove(id, out var entry);
            if (modifier != WinModifiers.None &&
                removed &&
                !CapturesSystemHotKeys(entry.Owner) &&
                !_switchSpoiled &&
                !Volatile.Read(ref _pointerUsed) &&
                IsLanguageSwitchChord(_switchChord) &&
                _switchChord == previousModifiers)
            {
                _switchChord = WinModifiers.None;
                ReplayLanguageSwitchChord(entry);
                Deliver(entry.Owner, keyEvent);
                return true;
            }
            if (_modifiers == WinModifiers.None)
            {
                _switchChord = WinModifiers.None;
                _switchSpoiled = false;
                Volatile.Write(ref _pointerUsed, false);
            }
            if (!removed)
            {
                return false;
            }
            Deliver(entry.Owner, keyEvent);
            return true;
        }

        var target = Volatile.Read(ref _target);
        if (target is null || Win32.GetForegroundWindow() != target.Window)
        {
            return false;
        }
        if (virtualKey == Win32.VkCapital && !target.CapturesSystemHotKeys)
        {
            Deliver(target, keyEvent);
            return false;
        }

        if (!CapturesSystemHotKeys(target))
        {
            if (_handedOffModifiers != WinModifiers.None)
            {
                return false;
            }
            if (IsWindowedSystemHotKey(virtualKey, _modifiers))
            {
                _switchSpoiled = true;
                _switchChord = WinModifiers.None;
                return HandOffToSystem(virtualKey, scanCode, isExtended);
            }
        }

        if (modifier != WinModifiers.None)
        {
            if (previousModifiers == WinModifiers.None)
            {
                _switchSpoiled = false;
                Volatile.Write(ref _pointerUsed, false);
            }
            if (!_switchSpoiled)
            {
                if (IsLanguageSwitchChord(_modifiers))
                {
                    _switchChord = _modifiers;
                }
                else if (_modifiers != modifier)
                {
                    _switchSpoiled = true;
                    _switchChord = WinModifiers.None;
                }
            }
        }
        else
        {
            _switchSpoiled = true;
            _switchChord = WinModifiers.None;
        }

        Intercepted[id] = new InterceptedKey(target, virtualKey, scanCode, isExtended, modifier);
        Deliver(target, keyEvent);
        return true;
    }

    private static bool CapturesSystemHotKeys(WinKeyTarget target) =>
        target.CapturesSystemHotKeys || Volatile.Read(ref _fullScreenWindows).Contains(target.Window);

    private static bool IsWindowedSystemHotKey(int virtualKey, WinModifiers modifiers)
    {
        var hasAlt = (modifiers & WinModifiers.Alt) != 0;
        var hasWin = (modifiers & WinModifiers.Win) != 0;
        var hasControl = (modifiers & WinModifiers.Control) != 0;
        if (virtualKey == VkTab)
        {
            return (hasAlt && !hasWin && !hasControl) || (hasWin && !hasAlt && !hasControl);
        }
        if (virtualKey == VkSpace)
        {
            return hasWin && !hasAlt && !hasControl;
        }
        return false;
    }

    private static bool IsLanguageSwitchChord(WinModifiers modifiers)
    {
        var hasShift = (modifiers & WinModifiers.Shift) != 0;
        var hasAlt = (modifiers & WinModifiers.Alt) != 0;
        var hasControl = (modifiers & WinModifiers.Control) != 0;
        var hasWin = (modifiers & WinModifiers.Win) != 0;
        return hasShift && !hasWin && (hasAlt ^ hasControl);
    }

    private static bool HandOffToSystem(int virtualKey, int scanCode, bool isExtended)
    {
        var held = new List<InterceptedKey>(4);
        var remaining = _modifiers;
        foreach (var (keyId, entry) in Intercepted.ToArray())
        {
            if (entry.Modifier == WinModifiers.None)
            {
                continue;
            }
            Intercepted.Remove(keyId);
            _handedOffModifiers |= entry.Modifier;
            remaining &= ~entry.Modifier;
            held.Add(entry);
            Deliver(
                entry.Owner,
                new WinKeyEvent(
                    entry.VirtualKey,
                    entry.ScanCode,
                    entry.IsExtended,
                    IsKeyDown: false,
                    Modifiers: EventModifiersOf(remaining),
                    CapsLock: _capsLock));
        }
        if (held.Count == 0)
        {
            return false;
        }

        var count = held.Count + 1;
        var inputs = stackalloc NativeInput[count];
        for (var i = 0; i < held.Count; i++)
        {
            inputs[i] = KeyboardInput(held[i].VirtualKey, held[i].ScanCode, held[i].IsExtended, keyUp: false);
        }
        inputs[held.Count] = KeyboardInput(virtualKey, scanCode, isExtended, keyUp: false);
        _ = Win32.SendInput((uint)count, inputs, sizeof(NativeInput));
        return true;
    }

    private static void ReplayLanguageSwitchChord(InterceptedKey released)
    {
        var others = new List<InterceptedKey>(2);
        foreach (var entry in Intercepted.Values)
        {
            if (entry.Modifier != WinModifiers.None)
            {
                others.Add(entry);
            }
        }

        var count = (others.Count + 1) * 2;
        var inputs = stackalloc NativeInput[count];
        var index = 0;
        for (var i = 0; i < others.Count; i++)
        {
            inputs[index++] = KeyboardInput(others[i].VirtualKey, others[i].ScanCode, others[i].IsExtended, keyUp: false);
        }
        inputs[index++] = KeyboardInput(released.VirtualKey, released.ScanCode, released.IsExtended, keyUp: false);
        inputs[index++] = KeyboardInput(released.VirtualKey, released.ScanCode, released.IsExtended, keyUp: true);
        for (var i = others.Count - 1; i >= 0; i--)
        {
            inputs[index++] = KeyboardInput(others[i].VirtualKey, others[i].ScanCode, others[i].IsExtended, keyUp: true);
        }
        _ = Win32.SendInput((uint)count, inputs, sizeof(NativeInput));
    }

    private static NativeInput KeyboardInput(int virtualKey, int scanCode, bool isExtended, bool keyUp) =>
        new()
        {
            Type = InputKeyboard,
            Union = new InputUnion
            {
                Keyboard = new KeybdInput
                {
                    VirtualKey = (ushort)virtualKey,
                    ScanCode = (ushort)scanCode,
                    Flags = (isExtended ? KeyEventFExtendedKey : 0u) | (keyUp ? KeyEventFKeyUp : 0u),
                },
            },
        };

    private static void Deliver(WinKeyTarget target, WinKeyEvent keyEvent) =>
        UiDispatcher.Post(() => target.Handler(keyEvent));
}
