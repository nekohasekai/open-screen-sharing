using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

public sealed class KeyShortcuts : INotifyPropertyChanged
{
    public static KeyShortcuts Shared { get; } = new(PreferenceStore.Shared);

    private const string ShortcutsKey = "keyboardShortcuts";
    private const string AppleMappingsKey = "keyboardMappings";
    private const string PcMappingsKey = "pcKeyboardMappings";
    private const string AutomaticMappingKey = "appleAutomaticMapping";
    private const string ModifierMappingsKey = "appleModifierMappings";
    private const string PointerReleaseKey = "windowsPointerReleaseModifiers";

    public static EventModifiers DefaultPointerRelease { get; } = EventModifiers.Control | EventModifiers.Option;

    private readonly PreferenceStore _store;
    private Dictionary<ShortcutAction, KeyShortcut> _assigned;
    private readonly Dictionary<MappingTarget, List<KeyMapping>> _mappings;
    private bool _automaticMapping;
    private List<EventModifiers> _modifierMappings;
    private EventModifiers _pointerRelease;
    private bool _isRecording;

    public event PropertyChangedEventHandler? PropertyChanged;

    private KeyShortcuts(PreferenceStore store)
    {
        _store = store;
        _assigned = _store.Value(ShortcutsKey, ModelJsonContext.Default.DictionaryShortcutActionKeyShortcut) ?? [];
        _automaticMapping = _store.Value(AutomaticMappingKey, ModelJsonContext.Default.NullableBoolean) ?? true;
        _modifierMappings = _store.Value(ModifierMappingsKey, ModelJsonContext.Default.ListEventModifiers) ?? [.. EventModifiers.All];
        _mappings = new Dictionary<MappingTarget, List<KeyMapping>>
        {
            [MappingTarget.Apple] = _store.Value(AppleMappingsKey, ModelJsonContext.Default.ListKeyMapping) ?? [],
            [MappingTarget.Pc] = _store.Value(PcMappingsKey, ModelJsonContext.Default.ListKeyMapping) ?? [],
        };
        _pointerRelease = _store.Value(PointerReleaseKey, ModelJsonContext.Default.NullableEventModifiers) ?? DefaultPointerRelease;
    }

    public bool IsRecording
    {
        get => _isRecording;
        set
        {
            if (_isRecording == value)
            {
                return;
            }
            _isRecording = value;
            NotifyChanged(nameof(IsRecording));
        }
    }

    public EventModifiers PointerRelease => _pointerRelease;

    public bool IsCustomized =>
        !_automaticMapping ||
        !_modifierMappings.SequenceEqual(EventModifiers.All) ||
        _pointerRelease != DefaultPointerRelease ||
        _assigned.Count > 0 ||
        _mappings.Values.Any(list => list.Count > 0);

    public bool AutomaticMapping
    {
        get => _automaticMapping;
        set
        {
            if (_automaticMapping == value)
            {
                return;
            }
            _automaticMapping = value;
            _store.Set(AutomaticMappingKey, value, ModelJsonContext.Default.Boolean);
            NotifyChanged(nameof(AutomaticMapping));
            NotifyChanged(nameof(IsCustomized));
        }
    }

    public EventModifiers MappedModifier(EventModifiers source) => _modifierMappings[EventModifiers.All.IndexOf(source)];

    public EventModifiers MappedModifiers(EventModifiers held)
    {
        var output = EventModifiers.None;
        for (var i = 0; i < EventModifiers.All.Count; i++)
        {
            if (held.Contains(EventModifiers.All[i]))
            {
                output |= _modifierMappings[i];
            }
        }
        return output;
    }

    public void SetModifier(EventModifiers source, EventModifiers output)
    {
        var index = EventModifiers.All.IndexOf(source);
        var other = _modifierMappings.IndexOf(output);
        if (index == other)
        {
            return;
        }
        (_modifierMappings[index], _modifierMappings[other]) = (_modifierMappings[other], _modifierMappings[index]);
        _store.Set(ModifierMappingsKey, _modifierMappings, ModelJsonContext.Default.ListEventModifiers);
        NotifyChanged(nameof(IsCustomized));
    }

    public KeyShortcut? Shortcut(ShortcutAction action) => _assigned.GetValueOrDefault(action);

    public ShortcutAction? Action(KeyShortcut? shortcut) =>
        shortcut is null
            ? null
            : _assigned.Where(entry => entry.Value == shortcut).Select(entry => (ShortcutAction?)entry.Key).FirstOrDefault();

    public void Set(KeyShortcut? shortcut, ShortcutAction action)
    {
        if (shortcut is null || shortcut.IsUnset)
        {
            _assigned.Remove(action);
        }
        else
        {
            _assigned[action] = shortcut;
        }
        _store.Set(ShortcutsKey, _assigned, ModelJsonContext.Default.DictionaryShortcutActionKeyShortcut);
        NotifyChanged(nameof(IsCustomized));
    }

    public IReadOnlyList<KeyMapping> Mappings(MappingTarget target) =>
        _mappings.TryGetValue(target, out var list) ? list : [];

    public KeyMapping? Mapping(KeyShortcut triggeredBy, MappingTarget target) =>
        Mappings(target).FirstOrDefault(m => m.Trigger == triggeredBy);

    public void Add(KeyMapping mapping, MappingTarget target)
    {
        var list = _mappings[target].ToList();
        list.Add(mapping);
        SetMappings(list, target);
    }

    public void Update(KeyMapping mapping, MappingTarget target)
    {
        var list = _mappings[target].ToList();
        var index = list.FindIndex(m => m.Id == mapping.Id);
        if (index < 0)
        {
            return;
        }
        list[index] = mapping;
        SetMappings(list, target);
    }

    public void RemoveMapping(Guid id, MappingTarget target)
    {
        var list = _mappings[target].Where(m => m.Id != id).ToList();
        SetMappings(list, target);
    }

    public AlertState? ConflictAlert(KeyShortcut shortcut, ShortcutAction? action, (MappingTarget Target, Guid Id)? mapping, Action commit)
    {
        string message;
        Action remove;
        if (Action(shortcut) is { } other && other != action)
        {
            message = L.Tr("“{0}” is assigned to “{1}”. Replacing removes it.", shortcut.LocalDisplayName, other.Title());
            remove = () => Set(null, other);
        }
        else
        {
            MappingTarget[] targets = mapping is { } edited ? [edited.Target] : Enum.GetValues<MappingTarget>();
            var conflicts = targets
                .Select(target => (Target: target, Mapping: Mapping(shortcut, target)))
                .Where(conflict => conflict.Mapping is { } found && found.Id != mapping?.Id)
                .Select(conflict => (conflict.Target, Mapping: conflict.Mapping!))
                .ToArray();
            if (conflicts.Length == 0)
            {
                return null;
            }
            var names = Formatting.List(conflicts.Select(conflict => conflict.Mapping.DisplayName(conflict.Target)).ToArray());
            message = conflicts.Length == 1
                ? L.Tr("“{0}” is mapped to {1}. Replacing removes that mapping.", shortcut.LocalDisplayName, names)
                : L.Tr("“{0}” is mapped to {1}. Replacing removes those mappings.", shortcut.LocalDisplayName, names);
            remove = () =>
            {
                foreach (var conflict in conflicts)
                {
                    RemoveMapping(conflict.Mapping.Id, conflict.Target);
                }
            };
        }
        return new AlertState(
            L.Tr("Shortcut In Use"),
            message,
            [
                new AlertAction(L.Tr("Cancel"), AlertRole.Cancel),
                new AlertAction(L.Tr("Replace"), IsDefault: true, Perform: () =>
                {
                    remove();
                    commit();
                }),
            ]);
    }

    public void SetPointerRelease(EventModifiers modifiers)
    {
        if (_pointerRelease == modifiers)
        {
            return;
        }
        _pointerRelease = modifiers;
        _store.Set(PointerReleaseKey, modifiers, ModelJsonContext.Default.EventModifiers);
        NotifyChanged(nameof(PointerRelease));
        NotifyChanged(nameof(IsCustomized));
    }

    public void RestoreDefaults()
    {
        _automaticMapping = true;
        _store.Remove(AutomaticMappingKey);
        _modifierMappings = [.. EventModifiers.All];
        _store.Remove(ModifierMappingsKey);
        NotifyChanged(nameof(AutomaticMapping));
        _assigned = [];
        _store.Remove(ShortcutsKey);
        foreach (var target in Enum.GetValues<MappingTarget>())
        {
            _mappings[target] = [];
            _store.Remove(MappingsKey(target));
        }
        _pointerRelease = DefaultPointerRelease;
        _store.Remove(PointerReleaseKey);
        NotifyChanged(nameof(PointerRelease));
        NotifyChanged(nameof(IsCustomized));
    }

    private void SetMappings(List<KeyMapping> list, MappingTarget target)
    {
        _mappings[target] = list;
        _store.Set(MappingsKey(target), list, ModelJsonContext.Default.ListKeyMapping);
        NotifyChanged(nameof(IsCustomized));
    }

    private static string MappingsKey(MappingTarget target) =>
        target == MappingTarget.Pc ? PcMappingsKey : AppleMappingsKey;

    private void NotifyChanged(string propertyName)
    {
        UiDispatcher.Post(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName)));
    }
}
