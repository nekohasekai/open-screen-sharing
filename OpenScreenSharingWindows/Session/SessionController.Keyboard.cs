using System.Text;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private static readonly EventModifiers CommandModifiers = EventModifiers.Control | EventModifiers.Option | EventModifiers.Command;

    private readonly record struct SentModifier(MacKey Key, EventModifiers Source);

    private readonly Dictionary<int, MacKey> _pressedKeys = [];
    private readonly Dictionary<EventModifiers, SentModifier> _sentModifiers = [];

    private bool _secureInput;
    private bool _capsLockEngaged;
    private MacKeyboardType _keyboardType = LocalKeyboard.KeyboardType;

    public bool CanPerform(SystemCommand command) =>
        _capabilities.HasFlag(command.Capability()) ||
        (_info.Platform != RemotePlatform.Pc && command.FallbackChord() is not null);

    public void Perform(SystemCommand command)
    {
        if (!IsControlling)
        {
            return;
        }
        if (_capabilities.HasFlag(command.Capability()))
        {
            _session?.SendSystemCommand(command);
        }
        else if (_info.Platform != RemotePlatform.Pc && command.FallbackChord() is { } chord)
        {
            TapKeys(chord.Modifiers, chord.Key);
        }
    }

    public void Perform(QuickInput input)
    {
        if (IsControlling)
        {
            PerformSteps(input.StepsFor(MappingTarget), EventModifiers.None);
        }
    }

    public void HandleWinKey(WinKeyEvent keyEvent)
    {
        if (keyEvent.VirtualKey == Win32.VkCapital)
        {
            if (IsControlling)
            {
                SetCapsLock(keyEvent.CapsLock);
            }
            return;
        }

        var id = keyEvent.PhysicalKey;
        if (!keyEvent.IsKeyDown)
        {
            if (_pressedKeys.Remove(id, out var pressed))
            {
                ReleaseKey(pressed);
            }
            return;
        }
        if (_pressedKeys.TryGetValue(id, out var repeating))
        {
            if (!repeating.IsModifier)
            {
                _session?.SendKey(repeating, _keyboardType, down: true);
            }
            return;
        }
        if (!IsControlling)
        {
            return;
        }
        _keyboardType = LocalKeyboard.LearnKeyboardType(_keyboardType, keyEvent);
        SetCapsLock(keyEvent.CapsLock);

        var held = keyEvent.Modifiers;
        var shortcut = keyEvent.IsModifier ? null : KeyShortcut.FromVirtualKey(keyEvent.VirtualKey, held, keyEvent.IsExtended);
        if (shortcut is not null && KeyShortcuts.Shared.Mapping(shortcut, MappingTarget) is { } mapping)
        {
            PerformSteps(mapping.Steps, held);
            return;
        }

        var manual = _info.Platform == RemotePlatform.Mac && !KeyShortcuts.Shared.AutomaticMapping;
        if (manual)
        {
            held = KeyShortcuts.Shared.MappedModifiers(held);
            keyEvent = keyEvent with { Modifiers = held };
        }
        if (LocalKeyboard.MacKeyFor(keyEvent, _keyboardType, _info.Platform) is not { } key)
        {
            return;
        }
        if (_secureInput && !Keysym.TypesInSecureInput(key.Keysym))
        {
            Alert = new AlertState(
                L.Tr("Typing Failed"),
                L.Tr("Password fields on the Mac accept only English characters."));
            return;
        }
        if (key.IsModifier)
        {
            PressModifier(id, key, manual);
            return;
        }

        if (_info.Platform == RemotePlatform.Mac)
        {
            var modifiers = held;
            if (!manual && shortcut is not null &&
                KeyTranslations.Output(shortcut) is { } output &&
                output.Chord(MappingTarget.Apple) is { } chord)
            {
                modifiers = chord.Modifiers;
                if (output.Key != shortcut.Key)
                {
                    key = chord.Key;
                }
            }
            SetSentModifiers(modifiers, held, held & CommandModifiers);
        }

        _pressedKeys[id] = key;
        _session?.SendKey(key, _keyboardType, down: true);
    }

    public void ReleaseAllKeys()
    {
        var keys = _pressedKeys.Values.OrderBy(key => key.IsModifier).ToArray();
        _pressedKeys.Clear();
        foreach (var key in keys)
        {
            if (_info.Platform != RemotePlatform.Mac || !key.IsModifier)
            {
                _session?.SendKey(key, _keyboardType, down: false);
            }
        }
        foreach (var sent in _sentModifiers.Values)
        {
            _session?.SendKey(sent.Key, _keyboardType, down: false);
        }
        _sentModifiers.Clear();

        if (_capsLockEngaged)
        {
            _capsLockEngaged = false;
            _session?.SendKey(MacKey.CapsLock, _keyboardType, down: false);
        }
        if (_pointerButtons != PointerButtons.None)
        {
            Release(_pointerButtons);
        }
    }

    private void PrepareModifiersForPointer()
    {
        WinKeyHook.NotifyPointerInput();
        if (_info.Platform != RemotePlatform.Mac)
        {
            return;
        }
        var held = HeldModifiers();
        if (!KeyShortcuts.Shared.AutomaticMapping)
        {
            SetSentModifiers(held, held);
            return;
        }
        if (held.IsDisjoint(EventModifiers.Control | EventModifiers.Command))
        {
            return;
        }
        var translated = held.Contains(EventModifiers.Control) ? (held - EventModifiers.Control) | EventModifiers.Command : held;
        SetSentModifiers(translated, held, EventModifiers.Control);
    }

    private void SyncCapsLockFromSystem()
    {
        if (IsControlling)
        {
            SetCapsLock(LocalKeyboard.IsCapsLockOn);
        }
    }

    private void SetCapsLock(bool engaged)
    {
        if (engaged == _capsLockEngaged || !_capabilities.HasFlag(SessionCapabilities.KeyCodes))
        {
            return;
        }
        _capsLockEngaged = engaged;
        _session?.SendKey(MacKey.CapsLock, _keyboardType, down: engaged);
    }

    private EventModifiers HeldModifiers()
    {
        var held = EventModifiers.None;
        foreach (var pressed in _pressedKeys.Values)
        {
            held |= pressed.Modifier;
        }
        return held;
    }

    private void PressModifier(int id, MacKey key, bool manual)
    {
        if (manual)
        {
            var mapped = KeyShortcuts.Shared.MappedModifier(key.Modifier);
            if (mapped != key.Modifier)
            {
                var left = MacKey.Modifiers.First(candidate => candidate.Modifier == mapped);
                key = key.Keysym is Keysym.ControlRight or Keysym.OptionRight or Keysym.ShiftRight or Keysym.CommandRight
                    ? new MacKey(left.Keysym + 1)
                    : left;
            }
        }
        _pressedKeys[id] = key;
        if (_info.Platform != RemotePlatform.Mac)
        {
            _session?.SendKey(key, _keyboardType, down: true);
            return;
        }
        var modifier = key.Modifier;
        if ((!manual && !modifier.IsDisjoint(EventModifiers.Command | EventModifiers.Control)) || _sentModifiers.ContainsKey(modifier))
        {
            return;
        }
        _sentModifiers[modifier] = new SentModifier(key, modifier);
        _session?.SendKey(key, _keyboardType, down: true);
    }

    private void ReleaseKey(MacKey key)
    {
        if (_info.Platform != RemotePlatform.Mac)
        {
            _session?.SendKey(key, _keyboardType, down: false);
            return;
        }
        if (!key.IsModifier)
        {
            _session?.SendKey(key, _keyboardType, down: false);
        }

        var held = HeldModifiers();
        if (held.IsDisjoint(CommandModifiers))
        {
            SetSentModifiers(held, held);
            return;
        }
        foreach (var (modifier, sent) in _sentModifiers.ToArray())
        {
            if (held.Contains(modifier) || (!sent.Source.IsEmpty && held.Contains(sent.Source)))
            {
                continue;
            }
            _sentModifiers.Remove(modifier);
            _session?.SendKey(sent.Key, _keyboardType, down: false);
        }
    }

    private void SetSentModifiers(EventModifiers modifiers, EventModifiers held, EventModifiers translatedSource = default)
    {
        foreach (var modifierKey in MacKey.Modifiers)
        {
            var modifier = modifierKey.Modifier;
            if (!modifiers.Contains(modifier))
            {
                continue;
            }
            var source = held.Contains(modifier) ? modifier : translatedSource;
            if (_sentModifiers.TryGetValue(modifier, out var sent))
            {
                _sentModifiers[modifier] = sent with { Source = source };
                continue;
            }
            var key = _pressedKeys.Values.FirstOrDefault(pressed => pressed.Modifier == modifier, modifierKey);
            _sentModifiers[modifier] = new SentModifier(key, source);
            _session?.SendKey(key, _keyboardType, down: true);
        }
        foreach (var (modifier, sent) in _sentModifiers.ToArray())
        {
            if (!modifiers.Contains(modifier))
            {
                _sentModifiers.Remove(modifier);
                _session?.SendKey(sent.Key, _keyboardType, down: false);
            }
        }
    }

    private void PerformSteps(IReadOnlyList<InputStep> steps, EventModifiers held)
    {
        var latched = EventModifiers.None;
        var down = new List<MacKey>();
        if (_info.Platform == RemotePlatform.Mac)
        {
            SetSentModifiers(EventModifiers.None, EventModifiers.None);
        }
        else
        {
            latched = held;
            down.AddRange(_pressedKeys.Values.Where(key => key.IsModifier));
        }

        var released = new List<MacKey>();
        foreach (var step in steps)
        {
            var chords = step is InputStep.KeyStep keyStep
                ? keyStep.Combo.Shortcuts.Select(shortcut => shortcut.Chord(MappingTarget)).OfType<KeyChord>().ToArray()
                : [];
            var wanted = chords.Length > 0 ? chords[0].Modifiers : EventModifiers.None;
            foreach (var key in down.ToArray())
            {
                if (wanted.Contains(key.Modifier))
                {
                    continue;
                }
                _session?.SendKey(key, _keyboardType, down: false);
                down.Remove(key);
                latched -= key.Modifier;
                released.Add(key);
            }

            switch (step)
            {
                case InputStep.KeyStep when chords.Length > 0:
                    TapKeys(wanted - latched, [.. chords.Select(chord => chord.Key)]);
                    break;
                case InputStep.KeyStep { Combo.Command: { } command }:
                    Perform(command);
                    break;
                case InputStep.TextStep text:
                    TypeText(text.Text);
                    break;
            }
        }

        foreach (var key in released)
        {
            _session?.SendKey(key, _keyboardType, down: true);
        }
    }

    private void TapKeys(EventModifiers modifiers, params ReadOnlySpan<MacKey> keys)
    {
        if (!IsControlling)
        {
            return;
        }
        var sequence = MacKey.Modifiers.Where(key => modifiers.Contains(key.Modifier)).Concat(keys.ToArray()).ToArray();
        foreach (var key in sequence)
        {
            _session?.SendKey(key, _keyboardType, down: true);
        }
        for (var i = sequence.Length - 1; i >= 0; i--)
        {
            _session?.SendKey(sequence[i], _keyboardType, down: false);
        }
    }

    private void TypeText(string text)
    {
        var run = new StringBuilder();
        foreach (var character in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'))
        {
            if (character is not ('\n' or '\t'))
            {
                run.Append(character);
                continue;
            }
            TypeTextRun(run.ToString());
            run.Clear();
            TapKeys(EventModifiers.None, character == '\n' ? MacKey.ReturnKey : MacKey.Tab);
        }
        TypeTextRun(run.ToString());
    }

    private void TypeTextRun(string text)
    {
        if (text.Length == 0)
        {
            return;
        }
        string sent;
        string? skippedNotice = null;
        if (_secureInput)
        {
            sent = new string(text.Where(char.IsAscii).ToArray());
            if (sent.Length != text.Length)
            {
                skippedNotice = L.Tr("Password fields on the Mac accept only English characters.");
            }
        }
        else if (_info.Dialect != ServerDialect.Apple)
        {
            sent = _capabilities.HasFlag(SessionCapabilities.UnicodeText)
                ? text
                : string.Concat(text.EnumerateRunes().Where(rune => rune.IsBmp).Select(rune => rune.ToString()));
            if (sent.Length != text.Length)
            {
                skippedNotice = L.Tr("“{0}” can’t receive emoji and some other characters, so they were skipped.", Title);
            }
        }
        else
        {
            sent = text;
        }

        try
        {
            // ScreensharingAgent's KeyMapDictionary_ConvertKeysym recognizes Unicode keysyms only with high word 0x0100,
            // and its PostKeyEvent posts one UTF-16 unit (ScreensharingAgent 756.36.5.2, macOS 27.0.1 26A434,
            // UUID DA1CD9BA-97A1-3758-B425-00FA34B428A3, sub_100035ba0 0x100035c7c..0x100035c8c,
            // sub_100027410 0x100027890..0x100027898).
            var pastes = !_secureInput &&
                         _info.Dialect == ServerDialect.Apple &&
                         (text.EnumerateRunes().Any(rune => !rune.IsBmp) ||
                          (_keyboardSource?.IsInputMethod ?? _capabilities.HasFlag(SessionCapabilities.KeyboardSource)));
            if (pastes)
            {
                _session?.PasteText(sent);
            }
            else if (sent.Length > 0)
            {
                _session?.SendText(sent);
            }
        }
        catch (Exception error)
        {
            Alert = AlertState.Failure(L.Tr("Typing Failed"), error);
            return;
        }
        if (skippedNotice is not null)
        {
            Alert = new AlertState(L.Tr("Typing Failed"), skippedNotice);
        }
    }
}
