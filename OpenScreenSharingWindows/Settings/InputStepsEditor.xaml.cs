using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed record KeyGroupChoice(string Title, IReadOnlyList<KeyGroupChoice.KeyEntry> Keys)
{
    public sealed record KeyEntry(string Name, string Label, bool IsCommand);

    public static IReadOnlyList<KeyGroupChoice> AllFor(MappingTarget target)
    {
        var result = new List<KeyGroupChoice>
        {
            FromChars(L.Tr("Letters"), "abcdefghijklmnopqrstuvwxyz"),
            FromChars(L.Tr("Numbers"), "1234567890"),
            FromChars(L.Tr("Symbols"), @"`-=[]\;',./"),
        };
        foreach (var group in Enum.GetValues<KeyShortcut.KeyGroup>())
        {
            var keys = KeyShortcut.KeysInGroup(group, target);
            if (keys.Count > 0)
            {
                result.Add(new KeyGroupChoice(
                    KeyShortcut.GroupTitle(group),
                    keys.Select(k => new KeyEntry(k.Name, k.Label(target), k.Command is not null)).ToArray()));
            }
        }
        return result;
    }

    private static KeyGroupChoice FromChars(string title, string chars) =>
        new(title, chars.Select(c => new KeyEntry(c.ToString(), char.ToUpperInvariant(c).ToString(), false)).ToArray());
}

public sealed record StepKeyKind(MappingTarget Target, string Title);

public sealed partial class ModifierToggle(InputStepItem owner, EventModifiers modifier, MappingTarget target) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Label { get; } = modifier.Label(target);

    public string Title { get; } = modifier.Title(target);

    public bool IsChecked
    {
        get => owner.Combo.EventModifiers.Contains(modifier);
        set => owner.SetCombo(new KeyCombo(
            owner.Combo.Keys,
            value ? owner.Combo.EventModifiers | modifier : owner.Combo.EventModifiers - modifier));
    }

    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
}

public sealed partial class InputStepItem : INotifyPropertyChanged
{
    private readonly InputStepsEditor _editor;
    private InputStep _step;
    private bool _isRecording;
    private bool _canMoveUp;
    private bool _canMoveDown;
    private bool _focusesText;
    private MenuFlyout? _keyMenu;

    internal InputStepItem(InputStepsEditor editor, InputStep step, bool focusesText = false)
    {
        _editor = editor;
        _step = step;
        _focusesText = focusesText;
        Modifiers = step is InputStep.KeyStep key
            ? EventModifiers.All.Select(modifier => new ModifierToggle(this, modifier, key.Target)).ToArray()
            : [];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public InputStep Step => _step;

    public IReadOnlyList<ModifierToggle> Modifiers { get; }

    public Visibility KeyVisibility => _step is InputStep.KeyStep ? Visibility.Visible : Visibility.Collapsed;

    public Visibility TextVisibility => _step is InputStep.TextStep ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ModifiersVisibility => _step is InputStep.KeyStep { Combo.Command: not null } ? Visibility.Collapsed : Visibility.Visible;

    public string KeyText => _isRecording ? L.Tr("Type Key") : KeyLabel ?? "";

    public Visibility KeyNoneVisibility => _isRecording || KeyLabel is not null ? Visibility.Collapsed : Visibility.Visible;

    public string Text
    {
        get => (_step as InputStep.TextStep)?.Text ?? "";
        set
        {
            _step = new InputStep.TextStep(value);
            _editor.PublishChange();
        }
    }

    public bool IsRecording
    {
        get => _isRecording;
        internal set
        {
            if (_isRecording == value)
            {
                return;
            }
            _isRecording = value;
            Raise(nameof(IsRecording));
            Raise(nameof(KeyText));
            Raise(nameof(KeyNoneVisibility));
        }
    }

    public bool CanMoveUp
    {
        get => _canMoveUp;
        internal set
        {
            _canMoveUp = value;
            Raise(nameof(CanMoveUp));
        }
    }

    public bool CanMoveDown
    {
        get => _canMoveDown;
        internal set
        {
            _canMoveDown = value;
            Raise(nameof(CanMoveDown));
        }
    }

    internal KeyCombo Combo => ((InputStep.KeyStep)_step).Combo;

    internal bool IsComplete =>
        _step switch
        {
            InputStep.TextStep text => text.Text.Length > 0,
            InputStep.KeyStep { Combo: var combo } =>
                combo.Keys.Count > 1 ||
                (combo.Keys.Count == 1 && combo.Shortcuts[0] is { } shortcut && (shortcut.HasCommandModifier || shortcut.IsNamed)),
            _ => false,
        };

    private string? KeyLabel =>
        _step is InputStep.KeyStep { Combo.Keys.Count: > 0 } key
            ? new KeyCombo(key.Combo.Keys, EventModifiers.None).DisplayName(key.Target)
            : null;

    public bool Record(ShortcutPress press)
    {
        var target = ((InputStep.KeyStep)_step).Target;
        switch (press)
        {
            case ShortcutPress.ClearPress:
                SetCombo(new KeyCombo([], Combo.EventModifiers));
                return true;
            case ShortcutPress.KeyShortcutPress { Shortcut: var shortcut } when shortcut.Chord(target) is not null:
                SetCombo(new KeyCombo([shortcut.Key], shortcut.EventModifiers.IsEmpty ? Combo.EventModifiers : shortcut.EventModifiers));
                return true;
            default:
                return false;
        }
    }

    public void Delete() => _editor.Remove(this);

    public void MoveUp() => _editor.Move(this, -1);

    public void MoveDown() => _editor.Move(this, 1);

    public void OnTextBoxLoaded(object sender, RoutedEventArgs e)
    {
        if (_focusesText)
        {
            _focusesText = false;
            ((TextBox)sender).Focus(FocusState.Programmatic);
        }
    }

    public void OpenKeyMenu(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        button.IsChecked = _isRecording;
        _keyMenu ??= BuildKeyMenu(((InputStep.KeyStep)_step).Target);
        _keyMenu.ShowAt(button);
    }

    internal void SetCombo(KeyCombo combo)
    {
        _step = ((InputStep.KeyStep)_step) with { Combo = combo };
        Raise(nameof(ModifiersVisibility));
        Raise(nameof(KeyText));
        Raise(nameof(KeyNoneVisibility));
        foreach (var modifier in Modifiers)
        {
            modifier.Refresh();
        }
        _editor.PublishChange();
    }

    private void ToggleKey(KeyGroupChoice.KeyEntry key)
    {
        var combo = Combo;
        if (key.IsCommand)
        {
            var same = combo.Keys.Count == 1 && combo.Keys[0] == key.Name;
            SetCombo(same ? KeyCombo.Empty : new KeyCombo([key.Name], EventModifiers.None));
            return;
        }
        if (combo.Command is not null)
        {
            SetCombo(new KeyCombo([key.Name], EventModifiers.None));
            return;
        }
        var keys = combo.Keys.ToList();
        if (!keys.Remove(key.Name))
        {
            keys.Add(key.Name);
        }
        SetCombo(new KeyCombo(keys, combo.EventModifiers));
    }

    private MenuFlyout BuildKeyMenu(MappingTarget target)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var typeKey = new MenuFlyoutItem { Text = L.Tr("Type Key"), Icon = AppIcons.Create(AppIcons.Keyboard) };
        typeKey.Click += (_, _) => _editor.Recorder.Recording = this;
        menu.Items.Add(typeKey);

        var keyItems = new List<(ToggleMenuFlyoutItem Item, string Name)>();
        foreach (var group in KeyGroupChoice.AllFor(target))
        {
            var submenu = new MenuFlyoutSubItem { Text = group.Title };
            foreach (var key in group.Keys)
            {
                var item = new ToggleMenuFlyoutItem { Text = key.Label };
                item.Click += (_, _) =>
                {
                    _editor.Recorder.Recording = null;
                    ToggleKey(key);
                };
                submenu.Items.Add(item);
                keyItems.Add((item, key.Name));
            }
            menu.Items.Add(submenu);
        }
        menu.Opening += (_, _) =>
        {
            foreach (var (item, name) in keyItems)
            {
                item.IsChecked = Combo.Keys.Contains(name);
            }
        };
        return menu;
    }

    private void Raise(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed partial class InputStepsEditor : UserControl
{
    public InputStepsEditor()
    {
        InitializeComponent();
        Items.CollectionChanged += OnItemsChanged;
    }

    public event EventHandler? StepsChanged;

    public ObservableCollection<InputStepItem> Items { get; } = [];

    public IReadOnlyList<InputStep> Steps => Items.Select(item => item.Step).ToArray();

    public bool IsComplete => Items.Count > 0 && Items.All(item => item.IsComplete);

    internal ShortcutRecorder Recorder { get; private set; } = null!;

    public static void TrackDialogSize(ContentDialog dialog, FrameworkElement content) =>
        DialogQueue.TrackRootSize(dialog, size =>
        {
            content.Width = Math.Clamp(size.Width - 128, 280, 552);
            content.MaxHeight = Math.Clamp(size.Height - 200, 160, 560);
            content.MinHeight = Math.Min(280, content.MaxHeight);
        });

    public void Initialize(IEnumerable<InputStep> steps, IReadOnlyList<StepKeyKind> keyKinds, ShortcutRecorder recorder)
    {
        Recorder = recorder;
        recorder.RecordingChanged += (_, _) =>
        {
            foreach (var item in Items)
            {
                item.IsRecording = ReferenceEquals(recorder.Recording, item);
            }
        };
        foreach (var step in steps)
        {
            Items.Add(new InputStepItem(this, step));
        }
        for (var index = 0; index < keyKinds.Count; index++)
        {
            var kind = keyKinds[index];
            var item = new MenuFlyoutItem { Text = kind.Title, Icon = AppIcons.Create(AppIcons.Keyboard) };
            item.Click += (_, _) => Items.Add(new InputStepItem(this, new InputStep.KeyStep(KeyCombo.Empty, kind.Target)));
            AddMenu.Items.Insert(index, item);
        }
    }

    internal void PublishChange() => StepsChanged?.Invoke(this, EventArgs.Empty);

    internal void Remove(InputStepItem item)
    {
        if (item.IsRecording)
        {
            Recorder.Recording = null;
        }
        Items.Remove(item);
    }

    internal void Move(InputStepItem item, int offset)
    {
        var index = Items.IndexOf(item);
        Items.Move(index, index + offset);
    }

    private void OnAddTextClick(object sender, RoutedEventArgs e) =>
        Items.Add(new InputStepItem(this, new InputStep.TextStep(""), focusesText: true));

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        for (var index = 0; index < Items.Count; index++)
        {
            Items[index].CanMoveUp = index > 0;
            Items[index].CanMoveDown = index < Items.Count - 1;
        }
        PublishChange();
    }
}
