using Io.Nekohasekai.ScreenSharing.App;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private bool _receivesAudio = true;
    private bool _sendsAudio;
    private AudioFormat? _microphoneFormat;
    private MicrophoneSender? _microphone;

    public bool ReceivesAudio => _receivesAudio;
    public bool SendsAudio => _sendsAudio;

    public void SetReceivesAudio(bool receivesAudio)
    {
        var changed = receivesAudio != _receivesAudio;
        _receivesAudio = receivesAudio;
        Notify(nameof(ReceivesAudio));
        RememberState();
        if (changed && _capabilities.HasFlag(SessionCapabilities.Audio) && _phase is SessionPhase.ConnectedPhase)
        {
            ReconnectNow();
            return;
        }
        _session?.SetReceivesAudio(receivesAudio);
    }

    public void SetSendsAudio(bool sendsAudio)
    {
        _ = ApplyAsync();

        async Task ApplyAsync()
        {
            if (sendsAudio && !await MicrophoneSender.RequestPermissionAsync())
            {
                AlertMicrophoneDenied();
                return;
            }
            if (sendsAudio == _sendsAudio)
            {
                return;
            }
            _sendsAudio = sendsAudio;
            Notify(nameof(SendsAudio));
            RememberState();
            UpdateMicrophone();
            if (_phase is SessionPhase.ConnectedPhase)
            {
                ReconnectNow();
            }
        }
    }

    internal void HandleMicrophoneFormat(AudioFormat? format)
    {
        _microphoneFormat = format;
        UpdateMicrophone();
    }

    private void UpdateMicrophone()
    {
        var format = _sendsAudio ? _microphoneFormat : null;
        if (_microphone?.Format == format)
        {
            return;
        }
        _microphone?.Dispose();
        _microphone = null;
        if (format is null)
        {
            return;
        }
        var session = _session;
        MicrophoneSender? sender = null;
        sender = new MicrophoneSender(
            format,
            data => session?.SendMicrophoneAudio(data),
            error => UiDispatcher.Post(() => MicrophoneFailed(sender!, error)));
        _microphone = sender;
    }

    private void MicrophoneFailed(MicrophoneSender sender, Exception error)
    {
        if (!ReferenceEquals(_microphone, sender))
        {
            return;
        }
        sender.Dispose();
        _microphone = null;
        if (error is UnauthorizedAccessException)
        {
            _sendsAudio = false;
            Notify(nameof(SendsAudio));
            RememberState();
            AlertMicrophoneDenied();
            return;
        }
        CurrentAlert = AlertState.Failure(L.Tr("Microphone Unavailable"), error);
    }

    private void AlertMicrophoneDenied()
    {
        CurrentAlert = new AlertState(
            Title: L.Tr("Microphone Unavailable"),
            Message: L.Tr("Access is turned off for this app in Settings."),
            Actions:
            [
                new AlertAction(L.Tr("Open Settings"), Perform: () =>
                {
                    _ = Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-microphone"));
                }),
                new AlertAction(L.Tr("OK"), AlertRole.Cancel),
            ]);
    }

    internal void AudioFailed(Exception error)
    {
        CurrentAlert = AlertState.Failure(L.Tr("Sound Unavailable"), error);
    }
}
