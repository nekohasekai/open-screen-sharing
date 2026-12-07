using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class QuickInputEditorDialog : ContentDialog, IDisposable
{
    private readonly Guid _id;
    private readonly bool _isNew;
    private readonly ShortcutRecorder _recorder;
    private bool _hasOpened;

    public QuickInputEditorDialog(QuickInput initial, bool isNew)
    {
        _id = initial.Id;
        _isNew = isNew;
        InitializeComponent();
        InputStepsEditor.TrackDialogSize(this, ContentScroll);
        Title = isNew ? L.Tr("Add Quick Input") : L.Tr("Edit Quick Input");
        NameBox.Text = initial.Name;

        _recorder = new ShortcutRecorder(ContentRoot, (target, press) => ((InputStepItem)target).Record(press));
        StepsEditor.Initialize(
            initial.Steps,
            [
                new StepKeyKind(MappingTarget.Apple, L.Tr("Apple Key")),
                new StepKeyKind(MappingTarget.Pc, L.Tr("PC Key")),
            ],
            _recorder);
        StepsEditor.StepsChanged += (_, _) => UpdatePrimaryButton();
        UpdatePrimaryButton();
    }

    private void UpdatePrimaryButton() =>
        IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(NameBox.Text) && StepsEditor.IsComplete;

    private void OnNameChanged(object sender, TextChangedEventArgs e) => UpdatePrimaryButton();

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (!_hasOpened)
        {
            _hasOpened = true;
            if (_isNew)
            {
                NameBox.Focus(FocusState.Programmatic);
            }
        }
    }

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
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
        var input = new QuickInput(_id, NameBox.Text.Trim(), StepsEditor.Steps);
        if (_isNew)
        {
            QuickInputs.Shared.Add(input);
        }
        else
        {
            QuickInputs.Shared.Update(input);
        }
    }

    public void Dispose() => _recorder.Dispose();
}
