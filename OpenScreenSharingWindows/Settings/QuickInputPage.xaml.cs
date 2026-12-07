using System.Collections.ObjectModel;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class QuickInputRow : INotifyPropertyChanged
{
    private readonly QuickInputPage _page;

    internal QuickInputRow(QuickInput input, QuickInputPage page)
    {
        Input = input;
        _page = page;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name => Input.Name;

    internal QuickInput Input { get; private set; }

    public void Edit() => _page.OpenEditor(Input, isNew: false);

    public void Delete() => QuickInputs.Shared.Remove(Input.Id);

    internal void Update(QuickInput input)
    {
        Input = input;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
    }
}

public sealed partial class QuickInputPage : SettingsPage
{
    public QuickInputPage()
    {
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("Quick Input"));
    }

    public ObservableCollection<QuickInputRow> Rows { get; } = [];

    protected override void OnAttached()
    {
        QuickInputs.Shared.PropertyChanged += OnInputsChanged;
        Bindings.Update();
        SyncRows();
    }

    protected override void OnDetached()
    {
        QuickInputs.Shared.PropertyChanged -= OnInputsChanged;
        Bindings.StopTracking();
    }

    internal void OpenEditor(QuickInput input, bool isNew) =>
        _ = Dialogs.ShowAsync(new QuickInputEditorDialog(input, isNew), XamlRoot);

    private void OnInputsChanged(object? sender, PropertyChangedEventArgs e) => SyncRows();

    private void SyncRows() =>
        ObservableCollectionSync.Sync(
            Rows,
            QuickInputs.Shared.Inputs,
            (row, input) => row.Input.Id == input.Id,
            input => new QuickInputRow(input, this),
            (row, input) => row.Update(input));

    private void OnAddClick(object sender, RoutedEventArgs e) =>
        OpenEditor(new QuickInput(Guid.NewGuid(), "", []), isNew: true);
}
