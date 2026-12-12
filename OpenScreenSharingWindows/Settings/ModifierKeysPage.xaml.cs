using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class ModifierKeyRow(EventModifiers source, ModifierKeysPage page) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title => source.Title(MappingTarget.Pc);

    public List<string> Options { get; } = EventModifiers.All.Select(key => key.Title(MappingTarget.Apple)).ToList();

    public int SelectedIndex
    {
        get => EventModifiers.All.IndexOf(KeyShortcuts.Shared.MappedModifier(source));
        set
        {
            if (value >= 0 && value != SelectedIndex)
            {
                KeyShortcuts.Shared.SetModifier(source, EventModifiers.All[value]);
                page.RefreshRows();
            }
        }
    }

    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedIndex)));
}

public sealed partial class ModifierKeysPage : SettingsPage
{
    public ModifierKeysPage()
    {
        Rows = EventModifiers.All.Select(key => new ModifierKeyRow(key, this)).ToList();
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("Modifier Keys"));
    }

    public List<ModifierKeyRow> Rows { get; }

    protected override void OnAttached() => RefreshRows();

    internal void RefreshRows()
    {
        foreach (var row in Rows)
        {
            row.Refresh();
        }
    }
}
