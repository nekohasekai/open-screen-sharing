using System.Collections.ObjectModel;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class ShortcutRow : INotifyPropertyChanged
{
    private readonly ShortcutGroupSettingsPage _page;
    private string? _shortcut;
    private bool _isRecording;

    internal ShortcutRow(ShortcutAction? action, string title, ShortcutGroupSettingsPage page)
    {
        Action = action;
        Title = title;
        _page = page;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; }

    public bool IsRecording
    {
        get => _isRecording;
        set => _page.SetRecording(value ? this : null);
    }

    public string ShortcutText => _isRecording ? L.Tr("Type Shortcut") : _shortcut ?? "";

    public Visibility NoneVisibility => _isRecording || _shortcut is not null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ClearVisibility =>
        Action is not null && _shortcut is not null && !_isRecording
            ? Visibility.Visible
            : Visibility.Collapsed;

    internal ShortcutAction? Action { get; }

    public void Clear() => KeyShortcuts.Shared.Set(null, Action!.Value);

    internal void Update(string? shortcut, bool isRecording)
    {
        if (_shortcut == shortcut && _isRecording == isRecording)
        {
            return;
        }
        _shortcut = shortcut;
        _isRecording = isRecording;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRecording)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShortcutText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NoneVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ClearVisibility)));
    }
}

public sealed partial class ShortcutGroupSettingsPage : SettingsPage
{
    private ShortcutRecorder? _recorder;
    private ShortcutGroup _group;

    public ShortcutGroupSettingsPage()
    {
        InitializeComponent();
    }

    public ObservableCollection<ShortcutRow> Rows { get; } = [];

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var group = (ShortcutGroup)e.Parameter;
        if (Rows.Count == 0 || _group != group)
        {
            _group = group;
            PageHeader.SetTitle(this, group.Title());
            Rows.Clear();
            foreach (var action in _group.Actions())
            {
                Rows.Add(new ShortcutRow(action, action.Title(), this));
                if (action == ShortcutAction.PointerLock)
                {
                    Rows.Add(new ShortcutRow(null, L.Tr("Release Pointer"), this));
                }
            }
        }
        UpdateRows();
    }

    internal void SetRecording(ShortcutRow? row) => _recorder?.Recording = row;

    protected override void OnAttached()
    {
        KeyShortcuts.Shared.PropertyChanged += OnShortcutsChanged;
        _recorder = new ShortcutRecorder(this, OnShortcutPressed, target => ((ShortcutRow)target).Action is null);
        _recorder.RecordingChanged += (_, _) => UpdateRows();
        UpdateRows();
    }

    protected override void OnDetached()
    {
        KeyShortcuts.Shared.PropertyChanged -= OnShortcutsChanged;
        _recorder?.Dispose();
        _recorder = null;
    }

    private void OnShortcutsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(KeyShortcuts.IsRecording))
        {
            UpdateRows();
        }
    }

    private void UpdateRows()
    {
        foreach (var row in Rows)
        {
            var shortcut = row.Action is { } action
                ? KeyShortcuts.Shared.Shortcut(action)?.LocalDisplayName
                : KeyShortcuts.Shared.PointerRelease.LocalDisplayName;
            row.Update(shortcut, ReferenceEquals(_recorder?.Recording, row));
        }
    }

    private bool OnShortcutPressed(object target, ShortcutPress press)
    {
        var action = ((ShortcutRow)target).Action;
        switch (press)
        {
            case ShortcutPress.ClearPress when action is { } cleared:
                KeyShortcuts.Shared.Set(null, cleared);
                return true;
            case ShortcutPress.KeyShortcutPress { Shortcut: { IsValidTrigger: true } shortcut } when action is { } assigned:
                if (KeyShortcuts.Shared.ConflictAlert(shortcut, assigned, null, () => KeyShortcuts.Shared.Set(shortcut, assigned)) is { } alert)
                {
                    _ = Dialogs.ShowAlertAsync(alert, XamlRoot);
                }
                else
                {
                    KeyShortcuts.Shared.Set(shortcut, assigned);
                }
                return true;
            case ShortcutPress.ModifierChordPress chordPress:
                KeyShortcuts.Shared.SetPointerRelease(chordPress.Modifiers);
                return true;
            default:
                return false;
        }
    }
}
