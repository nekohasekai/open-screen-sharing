namespace Io.Nekohasekai.ScreenSharing.Model;

public static class KeyTranslations
{
    private static readonly Dictionary<KeyShortcut, KeyShortcut> Table = BuildTable();

    public static KeyShortcut? Output(KeyShortcut shortcut)
    {
        if (Table.TryGetValue(shortcut, out var output))
        {
            return output;
        }
        if (!shortcut.EventModifiers.Contains(EventModifiers.Shift))
        {
            return null;
        }
        var unshifted = new KeyShortcut(shortcut.Key, shortcut.EventModifiers - EventModifiers.Shift);
        return Table.TryGetValue(unshifted, out output)
            ? new KeyShortcut(output.Key, output.EventModifiers | EventModifiers.Shift)
            : null;
    }

    private static Dictionary<KeyShortcut, KeyShortcut> BuildTable()
    {
        var table = new Dictionary<KeyShortcut, KeyShortcut>();
        var none = EventModifiers.None;
        var control = EventModifiers.Control;
        var option = EventModifiers.Option;
        var shift = EventModifiers.Shift;
        var command = EventModifiers.Command;

        foreach (var character in "zxcvafgsonpwtlrdbiuk0=-,/")
        {
            var key = character.ToString();
            table[new KeyShortcut(key, control)] = new KeyShortcut(key, command);
        }

        (KeyShortcut Trigger, KeyShortcut Output)[] pairs =
        [
            (new KeyShortcut("y", control), new KeyShortcut("z", shift | command)),
            (new KeyShortcut("f4", option), new KeyShortcut("q", command)),
            (new KeyShortcut("tab", option), new KeyShortcut("tab", command)),
            (new KeyShortcut("leftArrow", option), new KeyShortcut("[", command)),
            (new KeyShortcut("rightArrow", option), new KeyShortcut("]", command)),
            (new KeyShortcut("return", control), new KeyShortcut("return", command)),
            (new KeyShortcut("home", none), new KeyShortcut("leftArrow", command)),
            (new KeyShortcut("end", none), new KeyShortcut("rightArrow", command)),
            (new KeyShortcut("home", control), new KeyShortcut("upArrow", command)),
            (new KeyShortcut("end", control), new KeyShortcut("downArrow", command)),
            (new KeyShortcut("leftArrow", control), new KeyShortcut("leftArrow", option)),
            (new KeyShortcut("rightArrow", control), new KeyShortcut("rightArrow", option)),
            (new KeyShortcut("delete", control), new KeyShortcut("delete", option)),
            (new KeyShortcut("deleteForward", control), new KeyShortcut("deleteForward", option)),
        ];
        foreach (var (trigger, output) in pairs)
        {
            table[trigger] = output;
        }
        return table;
    }
}
