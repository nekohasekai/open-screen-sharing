using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class KeyMappingEditorDialog : ContentDialog, IDisposable
{
    private readonly Guid _id;
    private readonly MappingTarget _target;
    private readonly bool _isNew;
    private readonly ShortcutRecorder _recorder;

    private KeyShortcut _trigger;
    private bool _allowClose;

    public KeyMappingEditorDialog(KeyMapping initial, MappingTarget target, bool isNew)
    {
        _id = initial.Id;
        _target = target;
        _isNew = isNew;
        _trigger = initial.Trigger;
        InitializeComponent();
        InputStepsEditor.TrackDialogSize(this, ContentScroll);
        Title = isNew ? L.Tr("Add Mapping") : L.Tr("Edit Mapping");

        _recorder = new ShortcutRecorder(ContentRoot, OnPress);
        _recorder.RecordingChanged += (_, _) => UpdateTrigger();
        StepsEditor.Initialize(initial.Steps, [new StepKeyKind(target, L.Tr("Key"))], _recorder);
        StepsEditor.StepsChanged += (_, _) => UpdatePrimaryButton();

        UpdateTrigger();
    }

    private void UpdateTrigger()
    {
        var isRecording = ReferenceEquals(_recorder.Recording, TriggerButton);
        TriggerButton.IsChecked = isRecording;
        TriggerText.Text = isRecording ? L.Tr("Type Shortcut") : _trigger.IsUnset ? "" : _trigger.LocalDisplayName;
        TriggerNoneText.Visibility = isRecording || !_trigger.IsUnset ? Visibility.Collapsed : Visibility.Visible;
        UpdatePrimaryButton();
    }

    private void UpdatePrimaryButton() =>
        IsPrimaryButtonEnabled = !_trigger.IsUnset && StepsEditor.IsComplete;

    private void OnTriggerClick(object sender, RoutedEventArgs e) =>
        _recorder.Recording = TriggerButton.IsChecked == true ? TriggerButton : null;

    private bool OnPress(object target, ShortcutPress press)
    {
        if (target is InputStepItem item)
        {
            return item.Record(press);
        }
        switch (press)
        {
            case ShortcutPress.ClearPress:
                _trigger = KeyShortcut.Unset;
                return true;
            case ShortcutPress.KeyShortcutPress { Shortcut: { IsValidTrigger: true } shortcut }:
                _trigger = shortcut;
                return true;
            default:
                return false;
        }
    }

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }
        if (DialogQueue.IsSuspended(this))
        {
            _recorder.Recording = null;
            return;
        }
        if (_recorder.Recording is not null)
        {
            args.Cancel = true;
            _recorder.Recording = null;
            return;
        }
        if (args.Result != ContentDialogResult.Primary)
        {
            return;
        }
        if (KeyShortcuts.Shared.ConflictAlert(_trigger, null, (_target, _id), () => Commit(close: true)) is { } alert)
        {
            args.Cancel = true;
            var queue = DialogQueue.For(this);
            var xamlRoot = XamlRoot;
            UiDispatcher.Post(() => _ = queue?.ShowAlertAsync(alert, xamlRoot));
            return;
        }
        Commit(close: false);
    }

    private void Commit(bool close)
    {
        var mapping = new KeyMapping(_id, _trigger, StepsEditor.Steps);
        if (_isNew)
        {
            KeyShortcuts.Shared.Add(mapping, _target);
        }
        else
        {
            KeyShortcuts.Shared.Update(mapping, _target);
        }
        if (close)
        {
            _allowClose = true;
            DialogQueue.Close(this);
        }
    }

    public void Dispose() => _recorder.Dispose();
}
