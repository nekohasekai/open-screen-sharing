namespace Io.Nekohasekai.ScreenSharing.Model;

public readonly record struct MacKey(ushort? KeyCode, uint Keysym)
{
    public static readonly MacKey ReturnKey = new(36, Model.Keysym.ReturnKey);
    public static readonly MacKey Tab = new(48, Model.Keysym.Tab);
    public static readonly MacKey Space = new(49, Model.Keysym.Space);
    public static readonly MacKey Backspace = new(51, Model.Keysym.BackSpace);
    public static readonly MacKey Escape = new(53, Model.Keysym.Escape);
    public static readonly MacKey ForwardDelete = new(117, Model.Keysym.ForwardDelete);
    public static readonly MacKey Home = new(115, Model.Keysym.Home);
    public static readonly MacKey End = new(119, Model.Keysym.End);
    public static readonly MacKey PageUp = new(116, Model.Keysym.PageUp);
    public static readonly MacKey PageDown = new(121, Model.Keysym.PageDown);
    public static readonly MacKey Left = new(123, Model.Keysym.Left);
    public static readonly MacKey Right = new(124, Model.Keysym.Right);
    public static readonly MacKey Down = new(125, Model.Keysym.Down);
    public static readonly MacKey Up = new(126, Model.Keysym.Up);
    public static readonly MacKey Command = new(55, Model.Keysym.CommandLeft);
    public static readonly MacKey Shift = new(56, Model.Keysym.ShiftLeft);
    public static readonly MacKey Option = new(58, Model.Keysym.OptionLeft);
    public static readonly MacKey Control = new(59, Model.Keysym.ControlLeft);
    public static readonly MacKey Insert = new(null, Model.Keysym.Insert);
    public static readonly MacKey PrintScreen = new(null, Model.Keysym.PrintScreen);
    public static readonly MacKey Menu = new(null, Model.Keysym.Menu);

    // ScreensharingAgent sets the Caps Lock flag on key-down and clears it on key-up
    // (ScreensharingAgent 756.36.5.2, macOS 27.0.1 26A434, UUID DA1CD9BA-97A1-3758-B425-00FA34B428A3,
    // sub_1000350fc 0x1000351a4..0x10003529c, keyCode 0x39 jump table entry 0x1000352b8;
    // ScreensharingAgent 766.8, macOS 27.2 26B5101f, UUID D8791A89-6EDB-3A0A-A720-EC3F5FB1AD4F,
    // sub_100035484 0x10003552c..0x100035624, keyCode 0x39 jump table entry 0x100035640).
    public static readonly MacKey CapsLock = new(57, 0);

    public static IReadOnlyList<MacKey> Modifiers { get; } = [Control, Option, Shift, Command];

    internal static readonly ushort[] FunctionKeyCodes =
    [
        122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 113, 106, 64, 79, 80, 90,
    ];

    private static readonly Dictionary<uint, ushort> NamedKeyCodes = BuildNamedKeyCodes();

    public MacKey(uint keysym)
        : this(NamedKeyCodes.TryGetValue(keysym, out var code) ? code : null, keysym)
    {
    }

    public EventModifiers Modifier =>
        Keysym switch
        {
            Model.Keysym.ControlLeft or Model.Keysym.ControlRight => EventModifiers.Control,
            Model.Keysym.OptionLeft or Model.Keysym.OptionRight => EventModifiers.Option,
            Model.Keysym.ShiftLeft or Model.Keysym.ShiftRight => EventModifiers.Shift,
            Model.Keysym.CommandLeft or Model.Keysym.CommandRight => EventModifiers.Command,
            _ => EventModifiers.None,
        };

    public bool IsModifier => !Modifier.IsEmpty;

    public static MacKey Function(int number) =>
        new(number is >= 1 and <= 20 ? FunctionKeyCodes[number - 1] : null, Model.Keysym.Function(number));

    private static Dictionary<uint, ushort> BuildNamedKeyCodes()
    {
        var table = new Dictionary<uint, ushort>();
        ReadOnlySpan<MacKey> keys =
        [
            ReturnKey, Tab, Space, Backspace, Escape, ForwardDelete, Home, End, PageUp, PageDown,
            Left, Right, Down, Up, Command, Shift, Option, Control,
            new(54, Model.Keysym.CommandRight),
            new(60, Model.Keysym.ShiftRight),
            new(61, Model.Keysym.OptionRight),
            new(62, Model.Keysym.ControlRight),
            new(114, Model.Keysym.Help),
        ];
        foreach (var key in keys)
        {
            table[key.Keysym] = key.KeyCode!.Value;
        }
        for (var i = 0; i < FunctionKeyCodes.Length; i++)
        {
            table[Model.Keysym.Function(i + 1)] = FunctionKeyCodes[i];
        }
        return table;
    }
}

public enum MacKeyboardType
{
    Ansi,
    Iso,
    Jis,
}

public sealed record KeyChord(EventModifiers Modifiers, MacKey Key)
{
    public static KeyChord PreviousInputSource { get; } = new(EventModifiers.Control, MacKey.Space);
}

public readonly record struct MacInputSource(string Id)
{
    public bool IsInputMethod => !Id.StartsWith("com.apple.keylayout.", StringComparison.Ordinal);
}
