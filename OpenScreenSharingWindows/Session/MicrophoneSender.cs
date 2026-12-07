using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.Session;

internal sealed unsafe class MicrophoneSender : WasapiWorker
{
    private const int PacketsPerSecond = 50;
    private const long BufferDuration = 400_000;

    public AudioFormat Format { get; }

    private readonly Action<byte[]> _send;
    private readonly Action<Exception> _failed;
    private byte[] _packet;
    private int _filled;

    public static Task<bool> RequestPermissionAsync() => Task.Run(() =>
    {
        var comInitialized = Win32.CoInitializeEx(0, Win32.CoinitMultithreaded) >= 0;
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? client = null;
        try
        {
            enumerator = Win32.CreateComObject<IMMDeviceEnumerator>(Wasapi.ClsidMMDeviceEnumerator);
            device = enumerator.GetDefaultAudioEndpoint(Wasapi.EDataFlowCapture, Wasapi.ERoleCommunications);
            client = Win32.WrapComObject<IAudioClient>(device.Activate(Wasapi.IidIAudioClient, Win32.ClsctxAll, 0));
            var format = WaveFormatExtensible.CreatePcm16(48000, 1);
            client.Initialize(Wasapi.ShareModeShared, Wasapi.StreamFlagsAutoConvertPcm | Wasapi.StreamFlagsSrcDefaultQuality, 0, 0, &format, null);
            return true;
        }
        catch (Exception ex)
        {
            return ex is not UnauthorizedAccessException;
        }
        finally
        {
            Win32.FinalRelease(client);
            Win32.FinalRelease(device);
            Win32.FinalRelease(enumerator);
            if (comInitialized)
            {
                Win32.CoUninitialize();
            }
        }
    });

    public MicrophoneSender(AudioFormat format, Action<byte[]> send, Action<Exception> failed)
        : base(Wasapi.EDataFlowCapture, Wasapi.ERoleCommunications)
    {
        Format = format;
        _send = send;
        _failed = failed;
        _packet = new byte[format.SampleRate / PacketsPerSecond * format.Channels * sizeof(short)];
        Post(OpenStream);
        Start("MicrophoneSender");
    }

    protected override IDisposable CreateStream(IMMDevice device, Action<int> faulted)
    {
        _filled = 0;
        return new WasapiStream<IAudioCaptureClient>(
            device,
            WaveFormatExtensible.CreatePcm16(Format.SampleRate, Format.Channels),
            BufferDuration,
            Wasapi.IidIAudioCaptureClient,
            "MicrophoneSender.WASAPI",
            Capture,
            faulted);
    }

    protected override void Failed(Exception error) => _failed(error);

    private int Capture(IAudioClient client, IAudioCaptureClient capture, uint bufferFrames)
    {
        int blockAlign = Format.Channels * sizeof(short);
        while (true)
        {
            int hr = capture.GetNextPacketSize(out uint pending);
            if (hr < 0 || pending == 0)
            {
                return hr;
            }
            hr = capture.GetBuffer(out byte* data, out uint frames, out uint flags, out _, out _);
            if (hr < 0)
            {
                return hr;
            }
            bool silent = (flags & Wasapi.BufferFlagsSilent) != 0;
            int length = (int)frames * blockAlign;
            for (int offset = 0; offset < length;)
            {
                int count = Math.Min(length - offset, _packet.Length - _filled);
                Span<byte> target = _packet.AsSpan(_filled, count);
                if (silent)
                {
                    target.Clear();
                }
                else
                {
                    new ReadOnlySpan<byte>(data + offset, count).CopyTo(target);
                }
                offset += count;
                _filled += count;
                if (_filled == _packet.Length)
                {
                    byte[] packet = _packet;
                    _packet = new byte[packet.Length];
                    _filled = 0;
                    Post(() => _send(packet));
                }
            }
            hr = capture.ReleaseBuffer(frames);
            if (hr < 0)
            {
                return hr;
            }
        }
    }
}
