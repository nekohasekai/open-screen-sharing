using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private enum KeyboardSourceStep
    {
        Toggling,
        Selecting,
        Leaving,
        Returning,
    }

    private sealed record KeyboardSourceRequest(MacInputSource Source, KeyboardSourceStep Step);

    private List<MacInputSource> _keyboardSources = [];
    private MacInputSource? _keyboardSource;
    private MacInputSource? _previousKeyboardSource;
    private MacInputSource? _queuedKeyboardSource;
    private KeyboardSourceRequest? _keyboardSourceRequest;
    private bool? _lastLocalInputMethod;

    public void LocalKeyboardLayoutDidChange()
    {
        _keyboardType = LocalKeyboard.KeyboardType;
        SyncLocalInputMethod(force: true);
    }

    internal void HandleKeyboardSource(string? sourceId, bool secureInput)
    {
        MacInputSource? source = sourceId is null ? null : new MacInputSource(sourceId);
        var current = _keyboardSource;
        if (current is not null && source is not null && source != current)
        {
            _previousKeyboardSource = current;
        }
        _keyboardSource = source;
        _secureInput = secureInput;
        if (source is not { } reported)
        {
            return;
        }
        RememberKeyboardSource(reported);

        if (_keyboardSourceRequest is not { } request)
        {
            return;
        }
        switch (request.Step)
        {
            case KeyboardSourceStep.Toggling when reported == request.Source:
                AdvanceKeyboardSource(request.Source, null);
                break;
            case KeyboardSourceStep.Toggling when reported != current:
                AdvanceKeyboardSource(request.Source, KeyboardSourceStep.Selecting);
                break;
            case KeyboardSourceStep.Selecting when reported == request.Source:
                AdvanceKeyboardSource(request.Source, KeyboardSourceStep.Leaving);
                break;
            case KeyboardSourceStep.Leaving when reported != request.Source:
                AdvanceKeyboardSource(request.Source, KeyboardSourceStep.Returning);
                break;
            case KeyboardSourceStep.Returning when reported == request.Source:
                AdvanceKeyboardSource(request.Source, null);
                break;
        }
    }

    private void SyncLocalInputMethod(bool force)
    {
        var isInputMethod = LocalKeyboard.IsInputMethodActive(_screen?.WindowHandle ?? 0);
        var previous = _lastLocalInputMethod;
        _lastLocalInputMethod = isInputMethod;
        if (!force && (previous is null || previous == isInputMethod))
        {
            return;
        }
        if (_secureInput || _keyboardSource is not { } current || current.IsInputMethod == isInputMethod)
        {
            return;
        }
        var match = _keyboardSources.FindLastIndex(source => source.IsInputMethod == isInputMethod);
        if (match >= 0)
        {
            SelectKeyboardSource(_keyboardSources[match]);
        }
        else
        {
            TapKeys(KeyChord.PreviousInputSource.Modifiers, KeyChord.PreviousInputSource.Key);
        }
    }

    private void SelectKeyboardSource(MacInputSource source)
    {
        if (!IsControlling || _secureInput)
        {
            return;
        }
        if (_keyboardSourceRequest is not null)
        {
            _queuedKeyboardSource = source;
            return;
        }
        if (source == _keyboardSource)
        {
            return;
        }
        var initialStep = _previousKeyboardSource is null || _previousKeyboardSource == source
            ? KeyboardSourceStep.Toggling
            : KeyboardSourceStep.Selecting;
        AdvanceKeyboardSource(source, initialStep);
    }

    private void AdvanceKeyboardSource(MacInputSource source, KeyboardSourceStep? step)
    {
        if (step is not { } next)
        {
            _keyboardSourceRequest = null;
            if (_queuedKeyboardSource is { } queued)
            {
                _queuedKeyboardSource = null;
                SelectKeyboardSource(queued);
            }
            return;
        }

        if (next == KeyboardSourceStep.Selecting)
        {
            _session?.SelectKeyboardSource(source.Id);
        }
        else
        {
            TapKeys(KeyChord.PreviousInputSource.Modifiers, KeyChord.PreviousInputSource.Key);
        }
        var request = new KeyboardSourceRequest(source, next);
        _keyboardSourceRequest = request;
        _ = TimeOutKeyboardSourceAsync(request);
    }

    private async Task TimeOutKeyboardSourceAsync(KeyboardSourceRequest request)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        if (!ReferenceEquals(_keyboardSourceRequest, request))
        {
            return;
        }
        switch (request.Step)
        {
            case KeyboardSourceStep.Toggling:
                AdvanceKeyboardSource(request.Source, KeyboardSourceStep.Selecting);
                break;
            case KeyboardSourceStep.Selecting:
                AdvanceKeyboardSource(request.Source, KeyboardSourceStep.Leaving);
                break;
            case KeyboardSourceStep.Leaving:
                AdvanceKeyboardSource(request.Source, null);
                break;
            case KeyboardSourceStep.Returning:
                TapKeys(KeyChord.PreviousInputSource.Modifiers, KeyChord.PreviousInputSource.Key);
                AdvanceKeyboardSource(request.Source, null);
                break;
        }
    }

    private void RememberKeyboardSource(MacInputSource source)
    {
        if (source.Id.Length == 0 || _keyboardSources.Contains(source))
        {
            return;
        }
        _keyboardSources.Add(source);
        if (_keyboardSources.Count > 8)
        {
            _keyboardSources.RemoveRange(0, _keyboardSources.Count - 8);
        }
        SaveKeyboardSources();
    }

    private void SaveKeyboardSources()
    {
        if (_keyboardSources.Count > 0)
        {
            SaveToStore(store => store.SetKeyboardSources(_keyboardSources.Select(source => source.Id).ToArray(), _computerId));
        }
    }
}
