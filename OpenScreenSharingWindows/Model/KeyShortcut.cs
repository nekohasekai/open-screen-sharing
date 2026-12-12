using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.Model;

[JsonConverter(typeof(EventModifiersJsonConverter))]
public readonly record struct EventModifiers(int RawValue)
{
    public static readonly EventModifiers None = new(0);
    public static readonly EventModifiers Shift = new(1 << 1);
    public static readonly EventModifiers Control = new(1 << 2);
    public static readonly EventModifiers Option = new(1 << 3);
    public static readonly EventModifiers Command = new(1 << 4);

    public static ReadOnlyCollection<EventModifiers> All { get; } = new([Control, Option, Shift, Command]);

    public static EventModifiers Current
    {
        get
        {
            var modifiers = None;
            if (Win32.GetKeyState(0x11) < 0) modifiers |= Control;
            if (Win32.GetKeyState(0x12) < 0) modifiers |= Option;
            if (Win32.GetKeyState(0x10) < 0) modifiers |= Shift;
            if (Win32.GetKeyState(0x5B) < 0 || Win32.GetKeyState(0x5C) < 0) modifiers |= Command;
            return modifiers;
        }
    }

    public bool IsEmpty => RawValue == 0;

    public bool Contains(EventModifiers other) => (RawValue & other.RawValue) == other.RawValue;

    public bool IsDisjoint(EventModifiers other) => (RawValue & other.RawValue) == 0;

    public static EventModifiers operator |(EventModifiers left, EventModifiers right) =>
        new(left.RawValue | right.RawValue);

    public static EventModifiers operator &(EventModifiers left, EventModifiers right) =>
        new(left.RawValue & right.RawValue);

    public static EventModifiers operator -(EventModifiers left, EventModifiers right) =>
        new(left.RawValue & ~right.RawValue);

    public string LocalDisplayName => DisplayName(MappingTarget.Pc);

    public string Label(MappingTarget target) =>
        (target, RawValue) switch
        {
            (MappingTarget.Pc, 1 << 2) => "Ctrl",
            (MappingTarget.Pc, 1 << 3) => "Alt",
            (MappingTarget.Pc, 1 << 1) => "Shift",
            (MappingTarget.Pc, 1 << 4) => "Win",
            (_, 1 << 2) => "⌃",
            (_, 1 << 3) => "⌥",
            (_, 1 << 1) => "⇧",
            (_, 1 << 4) => "⌘",
            _ => "",
        };

    public string Title(MappingTarget target) =>
        (target, RawValue) switch
        {
            (MappingTarget.Pc, 1 << 2) => L.Tr("Ctrl Key"),
            (MappingTarget.Pc, 1 << 3) => L.Tr("Alt Key"),
            (MappingTarget.Pc, 1 << 4) => L.Tr("Windows Key"),
            (_, 1 << 2) => L.Tr("Control Key"),
            (_, 1 << 3) => L.Tr("Option Key"),
            (_, 1 << 1) => L.Tr("Shift Key"),
            (_, 1 << 4) => L.Tr("Command Key"),
            _ => "",
        };

    public string DisplayName(MappingTarget target)
    {
        var self = this;
        var labels = All.Where(self.Contains).Select(modifier => modifier.Label(target));
        return string.Join(target == MappingTarget.Pc ? "+" : "", labels);
    }
}

public sealed class EventModifiersJsonConverter : JsonConverter<EventModifiers>
{
    public override EventModifiers Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.GetInt32());

    public override void Write(Utf8JsonWriter writer, EventModifiers value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.RawValue);
}

public sealed record KeyShortcut(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("modifiers")] EventModifiers EventModifiers)
{
    public static KeyShortcut Unset { get; } = new("", EventModifiers.None);

    public sealed class NamedKey
    {
        private readonly Func<string> _symbolText;
        private readonly Func<string>? _titleText;
        private readonly string? _pcLabel;

        internal NamedKey(
            string name,
            Func<string> symbolText,
            Func<string>? titleText,
            string? pcLabel,
            MacKey? output,
            IReadOnlySet<MappingTarget> targets,
            bool standalone,
            SystemCommand? command)
        {
            Name = name;
            _symbolText = symbolText;
            _titleText = titleText;
            _pcLabel = pcLabel;
            Output = output;
            Targets = targets;
            Standalone = standalone;
            Command = command;
        }

        public string Name { get; }
        public MacKey? Output { get; }
        public IReadOnlySet<MappingTarget> Targets { get; }
        public bool Standalone { get; }
        public SystemCommand? Command { get; }

        public string Symbol
        {
            get
            {
                var raw = _symbolText();
                return raw.EnumerateRunes().Count() == 1 ? raw + "\uFE0E" : raw;
            }
        }

        public string Title => _titleText is not null ? _titleText() : Symbol;

        public string PcLabel => _pcLabel ?? Title;

        public string Label(MappingTarget target) => target == MappingTarget.Pc ? PcLabel : Title;
    }

    public enum KeyGroup
    {
        Editing,
        Navigation,
        FunctionKeys,
        Keypad,
        System,
        Control,
    }

    public static IReadOnlyList<NamedKey> KeysInGroup(KeyGroup group, MappingTarget target) =>
        GroupKeyNames(group)
            .Where(NamedKeys.ContainsKey)
            .Select(name => NamedKeys[name])
            .Where(k => k.Targets.Contains(target))
            .ToArray();

    public static string GroupTitle(KeyGroup group) =>
        group switch
        {
            KeyGroup.Editing => L.Tr("Editing"),
            KeyGroup.Navigation => L.Tr("Navigation"),
            KeyGroup.FunctionKeys => L.Tr("Function Keys"),
            KeyGroup.Keypad => L.Tr("Keypad"),
            KeyGroup.System => L.Tr("System"),
            KeyGroup.Control => L.Tr("Control"),
            _ => "",
        };

    private static IReadOnlyList<string> GroupKeyNames(KeyGroup group) =>
        group switch
        {
            KeyGroup.Editing => ["return", "tab", "space", "delete", "deleteForward", "escape", "insert"],
            KeyGroup.Navigation => ["home", "end", "pageUp", "pageDown", "upArrow", "downArrow", "leftArrow", "rightArrow"],
            KeyGroup.FunctionKeys => Enumerable.Range(1, 24).Select(n => $"f{n}").ToArray(),
            KeyGroup.Keypad =>
            [
                "numLock",
                .. Enumerable.Range(0, 10).Select(d => $"keypad{d}"),
                "keypadDecimal", "keypadPlus", "keypadMinus", "keypadMultiply", "keypadDivide", "keypadEqual", "keypadEnter",
            ],
            KeyGroup.System => ["printScreen", "scrollLock", "pause", "menu", "capsLock"],
            KeyGroup.Control => ["missionControl", "appWindows", "showDesktop", "launchpad"],
            _ => [],
        };

    private static readonly Dictionary<string, NamedKey> NamedKeys = BuildNamedKeys();
    private static readonly Dictionary<int, string> VirtualKeyNames = BuildVirtualKeyNames();
    private static readonly Dictionary<int, char> VirtualKeyOemCharacters = new()
    {
        [0xBD] = '-',
        [0xBB] = '=',
        [0xDB] = '[',
        [0xDD] = ']',
        [0xDC] = '\\',
        [0xBA] = ';',
        [0xDE] = '\'',
        [0xBC] = ',',
        [0xBE] = '.',
        [0xBF] = '/',
        [0xC0] = '`',
    };

    [JsonIgnore]
    public bool IsUnset => string.IsNullOrEmpty(Key);

    [JsonIgnore]
    public bool IsNamed => NamedKeys.ContainsKey(Key);

    [JsonIgnore]
    public SystemCommand? Command => NamedKeys.TryGetValue(Key, out var named) ? named.Command : null;

    [JsonIgnore]
    public bool HasCommandModifier =>
        !EventModifiers.IsDisjoint(EventModifiers.Command | EventModifiers.Option | EventModifiers.Control);

    [JsonIgnore]
    public bool IsValidTrigger =>
        HasCommandModifier || (NamedKeys.TryGetValue(Key, out var named) && named.Standalone);

    public KeyChord? Chord(MappingTarget target)
    {
        MacKey? output = null;
        if (NamedKeys.TryGetValue(Key, out var named))
        {
            output = named.Targets.Contains(target) ? named.Output : null;
        }
        else if (Rune.TryGetRuneAt(Key, 0, out var rune) && rune.Utf16SequenceLength == Key.Length)
        {
            output = new MacKey(Keysym.Character(rune.Value));
        }
        return output is { } macKey ? new KeyChord(EventModifiers, macKey) : null;
    }

    [JsonIgnore]
    public string LocalDisplayName => DisplayName(MappingTarget.Pc);

    public string DisplayName(MappingTarget target)
    {
        var named = NamedKeys.GetValueOrDefault(Key);
        if (target == MappingTarget.Apple)
        {
            return EventModifiers.DisplayName(target) + (named?.Symbol ?? Key.ToUpperInvariant());
        }
        var key = named?.PcLabel ?? Key.ToUpperInvariant();
        return EventModifiers.IsEmpty ? key : $"{EventModifiers.DisplayName(target)}+{key}";
    }

    public static KeyShortcut? FromVirtualKey(int virtualKey, EventModifiers modifiers, bool isExtendedKey)
    {
        if (virtualKey == 0x0D && isExtendedKey)
        {
            return new KeyShortcut("keypadEnter", modifiers);
        }
        if (VirtualKeyNames.TryGetValue(virtualKey, out var named))
        {
            return new KeyShortcut(named, modifiers);
        }
        var unshifted = Win32.MapVirtualKeyW((uint)virtualKey, Win32.MapvkVkToChar) & 0x7FFF_FFFFu;
        if (unshifted is > 0x20 and < 0xFFFF)
        {
            var lowered = char.ToLowerInvariant((char)unshifted);
            if (char.GetUnicodeCategory(lowered) is not UnicodeCategory.Control and not UnicodeCategory.Format &&
                lowered is < '\uF700' or > '\uF8FF')
            {
                return new KeyShortcut(lowered.ToString(), modifiers);
            }
        }
        if (virtualKey is >= 0x30 and <= 0x39)
        {
            return new KeyShortcut(((char)virtualKey).ToString(), modifiers);
        }
        if (virtualKey is >= 0x41 and <= 0x5A)
        {
            return new KeyShortcut(char.ToLowerInvariant((char)virtualKey).ToString(), modifiers);
        }
        if (VirtualKeyOemCharacters.TryGetValue(virtualKey, out var oem))
        {
            return new KeyShortcut(oem.ToString(), modifiers);
        }
        return null;
    }

    private static Dictionary<string, NamedKey> BuildNamedKeys()
    {
        var list = new List<NamedKey>();
        var both = new HashSet<MappingTarget> { MappingTarget.Apple, MappingTarget.Pc };
        var pc = new HashSet<MappingTarget> { MappingTarget.Pc };
        var apple = new HashSet<MappingTarget> { MappingTarget.Apple };
        var none = new HashSet<MappingTarget>();

        void Add(
            string name,
            Func<string> symbol,
            MacKey? output,
            Func<string>? title = null,
            string? pcLabel = null,
            IReadOnlySet<MappingTarget>? targets = null,
            bool standalone = false,
            SystemCommand? command = null)
        {
            list.Add(new NamedKey(name, symbol, title, pcLabel, output, targets ?? both, standalone, command));
        }

        Add("return", static () => "↩", MacKey.ReturnKey, static () => L.Tr("Return"), "Enter");
        Add("tab", static () => "⇥", MacKey.Tab, static () => L.Tr("Tab"), "Tab");
        Add("space", static () => L.Tr("Space"), MacKey.Space, pcLabel: "Space");
        Add("delete", static () => "⌫", MacKey.Backspace, static () => L.Tr("Delete"), "Backspace");
        Add("deleteForward", static () => "⌦", MacKey.ForwardDelete, static () => L.Tr("Forward Delete"), "Delete");
        Add("escape", static () => "⎋", MacKey.Escape, static () => L.Tr("Escape"), "Esc");
        Add("insert", static () => "Insert", MacKey.Insert, targets: pc, standalone: true);
        Add("help", static () => "Help", null, targets: none, standalone: true);
        Add("home", static () => "↖", MacKey.Home, static () => L.Tr("Home"), "Home");
        Add("end", static () => "↘", MacKey.End, static () => L.Tr("End"), "End");
        Add("pageUp", static () => "⇞", MacKey.PageUp, static () => L.Tr("Page Up"), "Page Up");
        Add("pageDown", static () => "⇟", MacKey.PageDown, static () => L.Tr("Page Down"), "Page Down");
        Add("upArrow", static () => "↑", MacKey.Up, static () => L.Tr("Up Arrow"), "↑");
        Add("downArrow", static () => "↓", MacKey.Down, static () => L.Tr("Down Arrow"), "↓");
        Add("leftArrow", static () => "←", MacKey.Left, static () => L.Tr("Left Arrow"), "←");
        Add("rightArrow", static () => "→", MacKey.Right, static () => L.Tr("Right Arrow"), "→");

        for (var n = 1; n <= 24; n++)
        {
            var number = n;
            Add($"f{number}", () => $"F{number}", MacKey.Function(number), targets: number <= 20 ? both : pc, standalone: true);
        }

        Add("numLock", static () => "⌧", new MacKey(71, Keysym.NumLock), static () => L.Tr("Clear"), "Num Lock");

        int[] keypadCodes = [82, 83, 84, 85, 86, 87, 88, 89, 91, 92];
        for (var digit = 0; digit < keypadCodes.Length; digit++)
        {
            var d = digit;
            var code = (ushort)keypadCodes[digit];
            Add($"keypad{d}", () => L.Tr("Keypad {0}", d.ToString(CultureInfo.InvariantCulture)), new MacKey(code, Keysym.Keypad(d)), pcLabel: $"Numpad {d}");
        }

        (string Name, string Legend, ushort KeyCode, uint Keysym)[] operators =
        [
            ("keypadDecimal", ".", 65, Keysym.KeypadDecimal),
            ("keypadPlus", "+", 69, Keysym.KeypadPlus),
            ("keypadMinus", "-", 78, Keysym.KeypadMinus),
            ("keypadMultiply", "*", 67, Keysym.KeypadMultiply),
            ("keypadDivide", "/", 75, Keysym.KeypadDivide),
            ("keypadEqual", "=", 81, Keysym.KeypadEqual),
        ];
        foreach (var op in operators)
        {
            var legend = op.Legend;
            Add(
                op.Name,
                () => L.Tr("Keypad {0}", legend),
                new MacKey(op.KeyCode, op.Keysym),
                pcLabel: $"Numpad {legend}",
                targets: op.Name == "keypadEqual" ? apple : both);
        }

        Add("keypadEnter", static () => "⌤", new MacKey(76, Keysym.KeypadEnter), static () => L.Tr("Keypad Enter"), "Numpad Enter");
        Add("printScreen", static () => "Print Screen", MacKey.PrintScreen, targets: pc, standalone: true);
        Add("scrollLock", static () => "Scroll Lock", new MacKey(null, Keysym.ScrollLock), targets: pc, standalone: true);
        Add("pause", static () => "Pause", new MacKey(null, Keysym.Pause), targets: pc, standalone: true);
        Add("menu", static () => "Menu", MacKey.Menu, targets: pc, standalone: true);
        Add("capsLock", static () => "Caps Lock", new MacKey(null, Keysym.CapsLock), targets: pc);
        Add("missionControl", static () => SystemCommand.MissionControl.Title(), null, targets: apple, command: SystemCommand.MissionControl);
        Add("appWindows", static () => SystemCommand.AppWindows.Title(), null, targets: apple, command: SystemCommand.AppWindows);
        Add("showDesktop", static () => SystemCommand.ShowDesktop.Title(), null, targets: apple, command: SystemCommand.ShowDesktop);
        Add("launchpad", static () => SystemCommand.Launchpad.Title(), null, targets: apple, command: SystemCommand.Launchpad);

        return list.ToDictionary(k => k.Name, StringComparer.Ordinal);
    }

    private static Dictionary<int, string> BuildVirtualKeyNames()
    {
        var map = new Dictionary<int, string>
        {
            [0x0D] = "return",
            [0x09] = "tab",
            [0x20] = "space",
            [0x08] = "delete",
            [0x2E] = "deleteForward",
            [0x1B] = "escape",
            [0x2D] = "insert",
            [0x2F] = "help",
            [0x24] = "home",
            [0x23] = "end",
            [0x21] = "pageUp",
            [0x22] = "pageDown",
            [0x26] = "upArrow",
            [0x28] = "downArrow",
            [0x25] = "leftArrow",
            [0x27] = "rightArrow",
            [0x90] = "numLock",
            [0x6E] = "keypadDecimal",
            [0x6B] = "keypadPlus",
            [0x6D] = "keypadMinus",
            [0x6A] = "keypadMultiply",
            [0x6F] = "keypadDivide",
            [0x2C] = "printScreen",
            [0x91] = "scrollLock",
            [0x13] = "pause",
            [0x5D] = "menu",
            [0x14] = "capsLock",
        };
        for (var digit = 0; digit <= 9; digit++)
        {
            map[0x60 + digit] = $"keypad{digit}";
        }
        for (var number = 1; number <= 24; number++)
        {
            map[0x70 + number - 1] = $"f{number}";
        }
        return map;
    }
}

public sealed record KeyCombo(
    [property: JsonPropertyName("keys")] IReadOnlyList<string> Keys,
    [property: JsonPropertyName("modifiers")] EventModifiers EventModifiers)
{
    public static KeyCombo Empty { get; } = new([], EventModifiers.None);

    [JsonIgnore]
    public IReadOnlyList<KeyShortcut> Shortcuts =>
        Keys.Select(k => new KeyShortcut(k, EventModifiers)).ToArray();

    [JsonIgnore]
    public SystemCommand? Command => Keys.Count == 1 ? Shortcuts[0].Command : null;

    public string DisplayName(MappingTarget target)
    {
        if (Keys.Count == 0)
        {
            return "";
        }
        var parts = new List<string>(Keys.Count)
        {
            new KeyShortcut(Keys[0], EventModifiers).DisplayName(target),
        };
        for (var i = 1; i < Keys.Count; i++)
        {
            parts.Add(new KeyShortcut(Keys[i], EventModifiers.None).DisplayName(target));
        }
        return string.Join("+", parts);
    }

    public bool Equals(KeyCombo? other) =>
        other is not null &&
        EventModifiers == other.EventModifiers &&
        Keys.SequenceEqual(other.Keys);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(EventModifiers);
        foreach (var key in Keys)
        {
            hash.Add(key);
        }
        return hash.ToHashCode();
    }
}
