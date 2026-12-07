using System.Numerics;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using WinRT.Interop;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public abstract record ShortcutPress
{
    private ShortcutPress()
    {
    }

    public sealed record ClearPress : ShortcutPress;

    public sealed record KeyShortcutPress(KeyShortcut Shortcut) : ShortcutPress;

    public sealed record ModifierChordPress(EventModifiers Modifiers) : ShortcutPress;
}

public sealed class ShortcutRecorder : IDisposable
{
    private const int VkEscape = 0x1B;
    private const int VkBack = 0x08;
    private const int VkDelete = 0x2E;

    private readonly FrameworkElement _host;
    private readonly Func<object, ShortcutPress, bool> _onPress;
    private readonly Func<object, bool>? _recordsModifierChord;

    private Window? _window;
    private WinKeyTarget? _keyTarget;
    private object? _recording;
    private EventModifiers _heldModifiers = EventModifiers.None;
    private bool _spoiled;

    public ShortcutRecorder(
        FrameworkElement host,
        Func<object, ShortcutPress, bool> onPress,
        Func<object, bool>? recordsModifierChord = null)
    {
        _host = host;
        _onPress = onPress;
        _recordsModifierChord = recordsModifierChord;
        _host.PreviewKeyDown += OnPreviewKey;
        _host.PreviewKeyUp += OnPreviewKey;
        _host.Unloaded += OnUnloaded;
    }

    public event EventHandler? RecordingChanged;

    public object? Recording
    {
        get => _recording;
        set
        {
            if (ReferenceEquals(_recording, value))
            {
                return;
            }
            var wasRecording = _recording is not null;
            var isRecording = value is not null;
            if (wasRecording && !isRecording)
            {
                WinKeyHook.Release(_keyTarget!);
                _window!.Activated -= OnWindowActivated;
            }
            _recording = value;
            _heldModifiers = EventModifiers.None;
            _spoiled = false;
            KeyShortcuts.Shared.IsRecording = isRecording;
            if (isRecording && !wasRecording)
            {
                _window ??= ScreenSharingApp.Current.MainWindow!;
                _keyTarget ??= new WinKeyTarget(WindowNative.GetWindowHandle(_window), OnKeyEvent, capturesSystemHotKeys: true);
                _window.Activated += OnWindowActivated;
                WinKeyHook.Capture(_keyTarget);
            }
            RecordingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        _host.PreviewKeyDown -= OnPreviewKey;
        _host.PreviewKeyUp -= OnPreviewKey;
        _host.Unloaded -= OnUnloaded;
        Recording = null;
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            Recording = null;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Recording = null;

    private void OnPreviewKey(object sender, KeyRoutedEventArgs e)
    {
        if (_recording is not null)
        {
            e.Handled = true;
        }
    }

    private void OnKeyEvent(WinKeyEvent keyEvent)
    {
        if (_recording is not { } target)
        {
            return;
        }
        var modifiers = keyEvent.Modifiers;
        if (keyEvent.IsModifier)
        {
            if (keyEvent.IsKeyDown)
            {
                if (_heldModifiers.IsEmpty)
                {
                    _spoiled = false;
                }
                _heldModifiers = modifiers;
                return;
            }
            var chord = _heldModifiers;
            _heldModifiers = modifiers;
            if (_recordsModifierChord?.Invoke(target) != true || _spoiled || !chord.Contains(modifiers) || chord == modifiers)
            {
                return;
            }
            _spoiled = true;
            Deliver(target, BitOperations.PopCount((uint)chord.RawValue) < 2 ? null : new ShortcutPress.ModifierChordPress(chord));
            return;
        }
        if (!keyEvent.IsKeyDown)
        {
            return;
        }

        _spoiled = true;
        if (keyEvent.VirtualKey == VkEscape && modifiers.IsEmpty)
        {
            Recording = null;
            return;
        }
        ShortcutPress? press;
        if (_recordsModifierChord?.Invoke(target) == true)
        {
            press = null;
        }
        else if (keyEvent.VirtualKey is VkBack or VkDelete && modifiers.IsEmpty)
        {
            press = new ShortcutPress.ClearPress();
        }
        else
        {
            press = KeyShortcut.FromVirtualKey(keyEvent.VirtualKey, modifiers, keyEvent.IsExtended) is { } shortcut
                ? new ShortcutPress.KeyShortcutPress(shortcut)
                : null;
        }
        Deliver(target, press);
    }

    private void Deliver(object target, ShortcutPress? press)
    {
        if (press is not null && _onPress(target, press))
        {
            Recording = null;
        }
        else
        {
            _ = Win32.MessageBeep(Win32.MbOk);
        }
    }
}
