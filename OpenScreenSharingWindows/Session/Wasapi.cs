using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.Session;

internal abstract class WasapiWorker(int dataFlow, int role) : IDisposable
{
    private readonly object _gate = new();
    private readonly Queue<Action> _queue = new();
    private bool _closed;
    private IMMDeviceEnumerator? _enumerator;
    private IDisposable? _stream;

    protected bool IsStreaming => _stream is not null;

    protected virtual double Deadline => double.PositiveInfinity;

    protected abstract IDisposable CreateStream(IMMDevice device, Action<int> faulted);

    protected abstract void Failed(Exception error);

    protected virtual void DeadlineReached()
    {
    }

    protected virtual void Closed()
    {
    }

    protected virtual void DefaultEndpointChanged()
    {
        if (_stream is null)
        {
            return;
        }
        CloseStream();
        OpenStream();
    }

    protected void Start(string name) =>
        new Thread(Run) { Name = name, IsBackground = true }.Start();

    protected void Post(Action action)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }
            _queue.Enqueue(action);
            Monitor.Pulse(_gate);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            Monitor.Pulse(_gate);
        }
    }

    protected void OpenStream()
    {
        IDisposable? stream = null;
        try
        {
            var device = _enumerator!.GetDefaultAudioEndpoint(dataFlow, role);
            try
            {
                stream = CreateStream(device, hr => Post(() => StreamFaulted(stream!, hr)));
            }
            finally
            {
                Win32.FinalRelease(device);
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
            return;
        }
        _stream = stream;
    }

    protected void CloseStream()
    {
        _stream?.Dispose();
        _stream = null;
    }

    private void StreamFaulted(IDisposable stream, int hr)
    {
        if (!ReferenceEquals(_stream, stream))
        {
            return;
        }
        CloseStream();
        if (hr is Wasapi.AudclntEDeviceInvalidated or Wasapi.AudclntEResourcesInvalidated)
        {
            OpenStream();
            return;
        }
        Failed(Marshal.GetExceptionForHR(hr)!);
    }

    private void Run()
    {
        var comInitialized = Win32.CoInitializeEx(0, Win32.CoinitMultithreaded) >= 0;
        EndpointNotifications? notifications = null;
        try
        {
            _enumerator = Win32.CreateComObject<IMMDeviceEnumerator>(Wasapi.ClsidMMDeviceEnumerator);
            var registering = new EndpointNotifications(dataFlow, role, () => Post(DefaultEndpointChanged));
            _enumerator.RegisterEndpointNotificationCallback(registering);
            notifications = registering;
            while (Next() is { } action)
            {
                action();
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
        finally
        {
            lock (_gate)
            {
                _closed = true;
                _queue.Clear();
            }
            CloseStream();
            Closed();
            if (notifications is not null)
            {
                _ = _enumerator!.UnregisterEndpointNotificationCallback(notifications);
            }
            Win32.FinalRelease(_enumerator);
            if (comInitialized)
            {
                Win32.CoUninitialize();
            }
        }
    }

    private Action? Next()
    {
        lock (_gate)
        {
            while (!_closed && _queue.Count == 0)
            {
                var remaining = Deadline - MonotonicClock.Now;
                if (remaining <= 0)
                {
                    return DeadlineReached;
                }
                Monitor.Wait(_gate, remaining < int.MaxValue / 1000.0 ? (int)Math.Ceiling(remaining * 1000) : Timeout.Infinite);
            }
            return _closed ? null : _queue.Dequeue();
        }
    }
}

[GeneratedComClass]
internal sealed partial class EndpointNotifications(int dataFlow, int role, Action changed) : IMMNotificationClient
{
    public int OnDeviceStateChanged(nint deviceId, uint newState) => Win32.SOk;

    public int OnDeviceAdded(nint deviceId) => Win32.SOk;

    public int OnDeviceRemoved(nint deviceId) => Win32.SOk;

    public int OnDefaultDeviceChanged(int changedFlow, int changedRole, nint defaultDeviceId)
    {
        if (changedFlow == dataFlow && changedRole == role)
        {
            changed();
        }
        return Win32.SOk;
    }

    public int OnPropertyValueChanged(nint deviceId, PropertyKey key) => Win32.SOk;
}

internal sealed unsafe class WasapiStream<TService> : IDisposable where TService : class
{
    public delegate int Pump(IAudioClient client, TService service, uint bufferFrames);

    private const uint StreamFlags = Wasapi.StreamFlagsEventCallback
        | Wasapi.StreamFlagsAutoConvertPcm
        | Wasapi.StreamFlagsSrcDefaultQuality
        | Wasapi.StreamFlagsNoPersist;

    private const int ServiceInterval = 200;

    private readonly AutoResetEvent _ready = new(false);
    private readonly IAudioClient _client = null!;
    private readonly TService _service = null!;
    private readonly uint _bufferFrames;
    private readonly Pump _pump;
    private readonly Action<int> _faulted;
    private readonly Thread _thread;
    private volatile bool _stopping;

    public WasapiStream(
        IMMDevice device,
        WaveFormatExtensible format,
        long bufferDuration,
        in Guid serviceIid,
        string name,
        Pump pump,
        Action<int> faulted)
    {
        _pump = pump;
        _faulted = faulted;
        try
        {
            _client = Win32.WrapComObject<IAudioClient>(device.Activate(Wasapi.IidIAudioClient, Win32.ClsctxAll, 0));
            _client.Initialize(Wasapi.ShareModeShared, StreamFlags, bufferDuration, 0, &format, null);
            _client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle());
            _bufferFrames = _client.GetBufferSize();
            _service = Win32.WrapComObject<TService>(_client.GetService(serviceIid));
            Marshal.ThrowExceptionForHR(pump(_client, _service, _bufferFrames));
            _client.Start();
        }
        catch
        {
            Release();
            throw;
        }
        _thread = new Thread(Run) { Name = name, IsBackground = true, Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    private void Run()
    {
        var comInitialized = Win32.CoInitializeEx(0, Win32.CoinitMultithreaded) >= 0;
        var task = Win32.AvSetMmThreadCharacteristicsW("Pro Audio", out _);
        try
        {
            while (true)
            {
                _ready.WaitOne(ServiceInterval);
                if (_stopping)
                {
                    return;
                }
                var hr = _pump(_client, _service, _bufferFrames);
                if (hr < 0)
                {
                    _faulted(hr);
                    return;
                }
            }
        }
        finally
        {
            if (task != 0)
            {
                Win32.AvRevertMmThreadCharacteristics(task);
            }
            if (comInitialized)
            {
                Win32.CoUninitialize();
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _ready.Set();
        _thread.Join();
        _ = _client.Stop();
        Release();
    }

    private void Release()
    {
        Win32.FinalRelease(_service);
        Win32.FinalRelease(_client);
        _ready.Dispose();
    }
}
