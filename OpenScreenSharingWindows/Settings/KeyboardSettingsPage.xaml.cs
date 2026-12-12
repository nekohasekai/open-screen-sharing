using System.Collections.ObjectModel;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class MappingRow : INotifyPropertyChanged
{
    private readonly MappingTarget _target;
    private readonly KeyboardSettingsPage _page;

    internal MappingRow(KeyMapping mapping, MappingTarget target, KeyboardSettingsPage page)
    {
        Mapping = mapping;
        _target = target;
        _page = page;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public KeyMapping Mapping { get; private set; }

    public string Trigger => Mapping.Trigger.LocalDisplayName;

    public string Output => Mapping.DisplayName(_target);

    public string AccessibleName => $"{Trigger} → {Output}";

    public void Edit() => _page.OpenEditor(Mapping, _target, isNew: false);

    public void Delete() => KeyShortcuts.Shared.RemoveMapping(Mapping.Id, _target);

    internal void Update(KeyMapping mapping)
    {
        Mapping = mapping;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Trigger)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Output)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccessibleName)));
    }
}

public sealed partial class MappingSection
{
    private readonly MappingTarget _target;
    private readonly KeyboardSettingsPage _page;

    internal MappingSection(MappingTarget target, bool isFirst, KeyboardSettingsPage page)
    {
        _target = target;
        _page = page;
        HeaderMargin = isFirst ? new Thickness(1, 0, 0, 6) : new Thickness(1, 24, 0, 6);
    }

    public string Title => _target.Title();

    public Thickness HeaderMargin { get; }

    public Visibility AutomaticMappingVisibility => _target == MappingTarget.Apple ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ModifierKeysVisibility(bool automatic) => automatic ? Visibility.Collapsed : AutomaticMappingVisibility;

    public void OpenModifierKeys() => _page.Frame.Navigate(typeof(ModifierKeysPage));

    public ObservableCollection<MappingRow> Rows { get; } = [];

    public void Add() => _page.OpenEditor(new KeyMapping(Guid.NewGuid(), KeyShortcut.Unset, []), _target, isNew: true);

    internal void Sync() =>
        ObservableCollectionSync.Sync(
            Rows,
            KeyShortcuts.Shared.Mappings(_target),
            (row, mapping) => row.Mapping.Id == mapping.Id,
            mapping => new MappingRow(mapping, _target, _page),
            (row, mapping) => row.Update(mapping));
}

public sealed partial class ShortcutGroupRow
{
    private readonly ShortcutGroup _group;
    private readonly KeyboardSettingsPage _page;

    internal ShortcutGroupRow(ShortcutGroup group, KeyboardSettingsPage page)
    {
        _group = group;
        _page = page;
    }

    public string Title => _group.Title();

    public void Open() => _page.OpenGroup(_group);
}

public sealed partial class KeyboardSettingsPage : SettingsPage
{
    public KeyboardSettingsPage()
    {
        Sections = Enum.GetValues<MappingTarget>()
            .Select((target, index) => new MappingSection(target, index == 0, this))
            .ToList();
        ShortcutGroups = Enum.GetValues<ShortcutGroup>()
            .Where(group => group.Actions().Count > 0)
            .Select(group => new ShortcutGroupRow(group, this))
            .ToList();
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("Keyboard"));
    }

    public List<MappingSection> Sections { get; }

    public List<ShortcutGroupRow> ShortcutGroups { get; }

    protected override void OnAttached()
    {
        KeyShortcuts.Shared.PropertyChanged += OnShortcutsChanged;
        Bindings.Update();
        SyncMappings();
    }

    protected override void OnDetached()
    {
        KeyShortcuts.Shared.PropertyChanged -= OnShortcutsChanged;
        Bindings.StopTracking();
    }

    internal void OpenEditor(KeyMapping mapping, MappingTarget target, bool isNew) =>
        _ = Dialogs.ShowAsync(new KeyMappingEditorDialog(mapping, target, isNew), XamlRoot);

    internal void OpenGroup(ShortcutGroup group) => Frame.Navigate(typeof(ShortcutGroupSettingsPage), group);

    private void OnShortcutsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(KeyShortcuts.IsRecording))
        {
            SyncMappings();
        }
    }

    private void SyncMappings()
    {
        foreach (var section in Sections)
        {
            section.Sync();
        }
    }

    private void OnRestoreDefaultsClick(object sender, RoutedEventArgs e) => KeyShortcuts.Shared.RestoreDefaults();
}
