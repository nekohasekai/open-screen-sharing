using System.Numerics;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.Session;

internal sealed class AudioRing
{
    private const int History = 4;

    public int Channels { get; }

    private readonly int _capacity;
    private readonly long _mask;
    private readonly float[] _samples;

    private long _written;
    private long _read;
    private long _target;
    private int _flushRequested;

    public AudioRing(int channels, int frames)
    {
        Channels = channels;
        _capacity = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(1, frames));
        _mask = _capacity - 1;
        _samples = new float[Channels * _capacity];
    }

    public long Written => Volatile.Read(ref _written);

    public long Target
    {
        get => Volatile.Read(ref _target);
        set => Volatile.Write(ref _target, value);
    }

    public void SetRead(long value) => Volatile.Write(ref _read, value);

    public void RequestFlush() => Volatile.Write(ref _flushRequested, 1);

    public bool ConsumeFlushRequest() => Interlocked.Exchange(ref _flushRequested, 0) != 0;

    public bool Write(float[][] source, int frames)
    {
        long end = Volatile.Read(ref _written);
        if (end + frames - Volatile.Read(ref _read) > _capacity - History)
        {
            return false;
        }
        for (int channel = 0; channel < Channels; channel++)
        {
            float[] from = source[channel];
            int baseOffset = channel * _capacity;
            int done = 0;
            int offset = (int)(end & _mask);
            while (done < frames)
            {
                int count = Math.Min(frames - done, _capacity - offset);
                Array.Copy(from, done, _samples, baseOffset + offset, count);
                done += count;
                offset = 0;
            }
        }
        Volatile.Write(ref _written, end + frames);
        return true;
    }

    public float Sample(int channel, long index) =>
        _samples[channel * _capacity + (int)(index & _mask)];
}

internal sealed unsafe class AudioOutput
{
    private const double FadeDuration = 0.005;
    private const int Lookahead = 3;
    private const double SlackSmoothing = 0.5;
    private const double RateGain = 0.25;
    private const double FasterLimit = 0.01;
    private const double SlowerLimit = 0.005;
    private const double DriftStart = 0.01;
    private const double DriftSettled = 0.002;
    private const double SkipThreshold = 0.08;

    private readonly AudioRing _ring;
    private readonly double _sampleRate;
    private readonly int _fadeFrames;
    private readonly double _skipFrames;
    private long _position;
    private double _phase;
    private bool _playing;
    private int _fadeIn;
    private double _smoothedSlack;
    private bool _adjusting;

    public static int FadeFrames(double sampleRate) =>
        Math.Max(1, (int)Math.Round(FadeDuration * sampleRate));

    public AudioOutput(AudioRing ring, double sampleRate)
    {
        _ring = ring;
        _sampleRate = sampleRate;
        _fadeFrames = FadeFrames(sampleRate);
        _skipFrames = SkipThreshold * sampleRate;
        _position = ring.Written;
        ring.SetRead(_position);
    }

    public bool Render(int count, float* interleavedOutput)
    {
        int channels = _ring.Channels;
        if (_ring.ConsumeFlushRequest())
        {
            _position = _ring.Written;
            _phase = 0.0;
            _playing = false;
            _ring.SetRead(_position);
        }

        long written = _ring.Written;
        double target = _ring.Target;
        double reserve = _fadeFrames + Lookahead;
        double slack = (written - _position) - _phase - count - reserve;

        if (!_playing)
        {
            if (slack < target)
            {
                Silence(interleavedOutput, channels, 0, count);
                return true;
            }
            if (slack - target > _skipFrames)
            {
                long skipped = (long)(slack - target);
                _position += skipped;
                slack -= skipped;
            }
            _playing = true;
            _fadeIn = _fadeFrames;
            _smoothedSlack = slack;
            _adjusting = false;
        }

        _smoothedSlack += (slack - _smoothedSlack) * Math.Min(1.0, count / (_sampleRate * SlackSmoothing));
        int skip = 0;
        if (_smoothedSlack - target > _skipFrames && slack - target > _fadeFrames)
        {
            skip = (int)(slack - target);
            _smoothedSlack -= skip;
        }

        double error = (_smoothedSlack - target) / _sampleRate;
        _adjusting = _adjusting ? Math.Abs(error) >= DriftSettled : Math.Abs(error) > DriftStart;
        double rate = _adjusting ? 1.0 + Math.Clamp(error * RateGain, -SlowerLimit, FasterLimit) : 1.0;

        int playable = Math.Max(0, (int)(((written - _position - skip - Lookahead) - _phase) / rate));
        bool runningDry = playable < count + _fadeFrames;
        int frames = Math.Min(count, playable);
        int fadeOut = runningDry ? Math.Min(_fadeFrames, frames) : 0;
        int crossfade = skip > 0 ? Math.Min(_fadeFrames, frames) : 0;

        long index = _position;
        double fraction = _phase;
        if (skip > 0 && crossfade == 0)
        {
            index += skip;
        }

        for (int frame = 0; frame < frames; frame++)
        {
            float gain = 1.0f;
            if (_fadeIn > 0)
            {
                gain = 1.0f - (float)_fadeIn / _fadeFrames;
                _fadeIn--;
            }
            if (frame >= frames - fadeOut)
            {
                gain *= (float)(frames - frame) / (fadeOut + 1);
            }
            float weight = frame < crossfade ? (float)(frame + 1) / (crossfade + 1) : 0.0f;
            int outBase = frame * channels;
            for (int channel = 0; channel < channels; channel++)
            {
                float value = Interpolate(channel, index, fraction);
                if (frame < crossfade)
                {
                    value = value * (1.0f - weight) + Interpolate(channel, index + skip, fraction) * weight;
                }
                interleavedOutput[outBase + channel] = value * gain;
            }
            fraction += rate;
            int whole = (int)fraction;
            index += whole;
            fraction -= whole;
            if (frame + 1 == crossfade)
            {
                index += skip;
            }
        }

        Silence(interleavedOutput, channels, frames, count);
        _position = index;
        _phase = fraction;
        _ring.SetRead(_position);
        if (runningDry)
        {
            _playing = false;
        }
        return frames == 0;
    }

    private float Interpolate(int channel, long index, double phase)
    {
        float b = _ring.Sample(channel, index);
        if (phase <= 0.0)
        {
            return b;
        }
        float a = _ring.Sample(channel, index - 1);
        float c = _ring.Sample(channel, index + 1);
        float d = _ring.Sample(channel, index + 2);
        float t = (float)phase;
        return b + 0.5f * t * (c - a + t * (2.0f * a - 5.0f * b + 4.0f * c - d + t * (3.0f * (b - c) + d - a)));
    }

    private static void Silence(float* output, int channels, int startFrame, int endFrame)
    {
        if (startFrame >= endFrame)
        {
            return;
        }
        new Span<float>(output + startFrame * channels, (endFrame - startFrame) * channels).Clear();
    }
}

internal sealed unsafe class AudioPlayer : WasapiWorker
{
    private const double MinimumTarget = 0.015;
    private const double MaximumTarget = 0.25;
    private const int LagWindow = 1500;
    private const int ReviewInterval = 25;
    private const double TargetDecay = 0.003;
    private const double MaximumFilledLoss = 0.11;
    private const int FadedPackets = 3;
    private const double MinimumPause = 0.05;
    private const double MaximumPause = 600.0;
    private const double RestartJump = 1.0;
    private const double QuietLimit = 60.0;
    private const float AudibleLevel = 1.0f / 32768.0f;
    private const double BlockedRetryInterval = 5.0;
    private const long BufferDuration = 300_000;

    private readonly Action<Exception> _failed;
    private readonly int _rate;
    private readonly double _sampleRate;
    private readonly int _channels;
    private readonly int _outputChannels;
    private readonly int _packetFrames;
    private readonly int _fadeFrames;
    private readonly NativeAudioDecoder? _decoder;
    private readonly float[] _decoded = [];
    private readonly AudioRing _ring;

    private double? _blockedSince;
    private bool _reportsFailure = true;
    private float[][]? _previous;
    private int _undecoded;
    private double? _origin;
    private long _lastTimestamp;
    private double _lastArrival;
    private long _mediaFrames;
    private double _lastLag;
    private readonly double[] _lags = new double[LagWindow];
    private int _lagCount;
    private int _nextLag;
    private double _earliestLag;
    private int _unreviewed;
    private double _target = MinimumTarget;
    private double _lastSound = double.NegativeInfinity;

    public AudioPlayer(AudioFormat format, Action<Exception> failed)
        : base(Wasapi.EDataFlowRender, Wasapi.ERoleMultimedia)
    {
        _failed = failed;
        _rate = format.SampleRate;
        _sampleRate = format.SampleRate;
        _channels = Math.Max(1, format.Channels);
        _outputChannels = Math.Min(_channels, 2);
        _packetFrames = Math.Max(1, format.FramesPerPacket);
        _fadeFrames = AudioOutput.FadeFrames(_sampleRate);
        if (format.FormatID != AudioFormat.LinearPcm)
        {
            _decoder = NativeAudioDecoder.Create(_rate, _channels, format.MagicCookie);
            _decoded = new float[Math.Max(_packetFrames * 4, 4096) * _channels];
        }
        _ring = new AudioRing(_outputChannels, 2 * _rate);
        _ring.Target = (long)(MinimumTarget * _sampleRate);
        Start("AudioPlayer");
    }

    public void Enqueue(AudioAccessUnit unit)
    {
        var arrival = MonotonicClock.Now;
        Post(() => Receive(unit, arrival));
    }

    protected override double Deadline =>
        IsStreaming ? _lastSound + QuietLimit : _blockedSince + BlockedRetryInterval ?? double.PositiveInfinity;

    protected override void DeadlineReached()
    {
        if (IsStreaming)
        {
            CloseStream();
            return;
        }
        _blockedSince = null;
        _reportsFailure = false;
    }

    protected override void DefaultEndpointChanged()
    {
        if (_blockedSince is not null)
        {
            _blockedSince = null;
            _reportsFailure = true;
        }
        base.DefaultEndpointChanged();
    }

    protected override IDisposable CreateStream(IMMDevice device, Action<int> faulted)
    {
        var output = new AudioOutput(_ring, _sampleRate);
        var stream = new WasapiStream<IAudioRenderClient>(
            device,
            WaveFormatExtensible.CreateIeeeFloat(_rate, _outputChannels),
            BufferDuration,
            Wasapi.IidIAudioRenderClient,
            "AudioPlayer.WASAPI",
            (client, render, bufferFrames) => Render(output, client, render, bufferFrames),
            faulted);
        _reportsFailure = true;
        return stream;
    }

    protected override void Failed(Exception error)
    {
        _blockedSince = MonotonicClock.Now;
        if (_reportsFailure)
        {
            _failed(error);
        }
    }

    protected override void Closed() => _decoder?.Dispose();

    private static int Render(AudioOutput output, IAudioClient client, IAudioRenderClient render, uint bufferFrames)
    {
        int hr = client.GetCurrentPadding(out uint padding);
        if (hr < 0)
        {
            return hr;
        }
        uint available = bufferFrames - padding;
        if (available == 0)
        {
            return 0;
        }
        hr = render.GetBuffer(available, out byte* buffer);
        if (hr < 0)
        {
            return hr;
        }
        bool silent = output.Render((int)available, (float*)buffer);
        return render.ReleaseBuffer(available, silent ? Wasapi.BufferFlagsSilent : 0);
    }

    private void Receive(AudioAccessUnit unit, double arrival)
    {
        Measure(arrival, unit.Timestamp, unit.Lost);
        int lost = unit.Lost + _undecoded;
        if (Decode(unit.Data) is not { } pcm)
        {
            _undecoded = lost + 1;
            return;
        }
        _undecoded = 0;

        if (IsAudible(pcm))
        {
            _lastSound = arrival;
            if (!IsStreaming && _blockedSince is null)
            {
                OpenStream();
            }
        }

        if (IsStreaming)
        {
            if (lost > 0)
            {
                Conceal(lost, pcm);
            }
            Write(pcm, pcm[0].Length);
        }

        _previous = pcm;
    }

    private static bool IsAudible(float[][] pcm)
    {
        foreach (float[] samples in pcm)
        {
            foreach (float sample in samples)
            {
                if (MathF.Abs(sample) > AudibleLevel)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private void Measure(double arrival, long timestamp, int lost)
    {
        if (_origin is not double origin)
        {
            RestartMeasuring(arrival, timestamp);
            return;
        }

        long counted = (long)(lost + 1) * _packetFrames;
        long step = timestamp - _lastTimestamp;
        double pause = (step - counted) / _sampleRate;
        bool paused = pause > MinimumPause && pause < MaximumPause && arrival - _lastArrival > pause * 0.5;
        _lastTimestamp = timestamp;
        _lastArrival = arrival;
        _mediaFrames += paused ? step : counted;

        double lag = arrival - origin - _mediaFrames / _sampleRate;
        if (Math.Abs(lag - _lastLag) >= RestartJump)
        {
            RestartMeasuring(arrival, timestamp);
            return;
        }

        _lastLag = lag;
        _lags[_nextLag] = lag;
        _lagCount = Math.Min(_lagCount + 1, LagWindow);
        _nextLag = (_nextLag + 1) % LagWindow;
        _earliestLag = Math.Min(_earliestLag, lag);
        _target = Math.Max(_target, Math.Min(lag - _earliestLag + MinimumTarget, MaximumTarget));

        _unreviewed++;
        if (_unreviewed >= ReviewInterval)
        {
            _unreviewed = 0;
            double lowest = _lags[0];
            double highest = _lags[0];
            for (int i = 1; i < _lagCount; i++)
            {
                lowest = Math.Min(lowest, _lags[i]);
                highest = Math.Max(highest, _lags[i]);
            }
            _earliestLag = lowest;
            double wanted = Math.Min(highest - _earliestLag + MinimumTarget, MaximumTarget);
            double decay = TargetDecay * (ReviewInterval * _packetFrames) / _sampleRate;
            _target = Math.Max(wanted, _target - decay);
        }

        _ring.Target = (long)(_target * _sampleRate);
    }

    private void RestartMeasuring(double arrival, long timestamp)
    {
        _origin = arrival;
        _lastTimestamp = timestamp;
        _lastArrival = arrival;
        _mediaFrames = 0;
        _lastLag = 0.0;
        _lagCount = 0;
        _nextLag = 0;
        _earliestLag = 0.0;
        _unreviewed = 0;
    }

    private void Conceal(int lost, float[][] next)
    {
        if (_previous is not { } previous)
        {
            return;
        }
        int last = previous[0].Length - 1;
        if (last < 1)
        {
            return;
        }

        int lostFrames = lost * _packetFrames;
        int filled = lostFrames / _sampleRate <= Math.Max(MaximumFilledLoss, _target) ? lostFrames : 0;
        int joined = Math.Min(_fadeFrames, next[0].Length);
        float[][] fill = Planes(filled + joined);
        float fading = FadedPackets * _packetFrames;
        for (int channel = 0; channel < _outputChannels; channel++)
        {
            float[] source = previous[channel];
            float[] concealed = fill[channel];
            float[] destination = next[channel];
            for (int frame = 0; frame < filled + joined; frame++)
            {
                int turn = (frame + 1) % (2 * last);
                int index = turn <= last ? last - turn : turn - last;
                concealed[frame] = source[index] * MathF.Max(0.0f, 1.0f - frame / fading);
            }
            for (int frame = 0; frame < joined; frame++)
            {
                float weight = (float)(frame + 1) / (joined + 1);
                destination[frame] = concealed[filled + frame] * (1.0f - weight) + destination[frame] * weight;
            }
        }

        if (filled > 0)
        {
            Write(fill, filled);
        }
    }

    private void Write(float[][] pcm, int frames)
    {
        if (!_ring.Write(pcm, frames))
        {
            _ring.RequestFlush();
        }
    }

    private float[][]? Decode(byte[] data)
    {
        if (_decoder is null)
        {
            ReadOnlySpan<short> samples = MemoryMarshal.Cast<byte, short>(data.AsSpan());
            int frames = samples.Length / _channels;
            if (frames == 0)
            {
                return null;
            }
            float[][] pcm = Planes(frames);
            for (int frame = 0; frame < frames; frame++)
            {
                for (int channel = 0; channel < _outputChannels; channel++)
                {
                    pcm[channel][frame] = samples[frame * _channels + channel] / 32768.0f;
                }
            }
            return pcm;
        }

        int decoded = _decoder.Decode(data, _decoded);
        if (decoded == 0)
        {
            return null;
        }
        float[][] output = Planes(decoded);
        for (int frame = 0; frame < decoded; frame++)
        {
            for (int channel = 0; channel < _outputChannels; channel++)
            {
                output[channel][frame] = _decoded[frame * _channels + channel];
            }
        }
        return output;
    }

    private float[][] Planes(int frames)
    {
        float[][] planes = new float[_outputChannels][];
        for (int channel = 0; channel < _outputChannels; channel++)
        {
            planes[channel] = new float[frames];
        }
        return planes;
    }
}
