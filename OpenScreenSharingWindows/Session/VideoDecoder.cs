using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed unsafe class VideoDecoder : IDisposable
{
    private const int MaxQueuedUnits = 8;
    private const int MaxQueuedFrames = 4;
    private const int MaxInFlight = 8;
    private const int MaxPendingFrames = 4;
    private const int RejectionLimit = 10;
    private static readonly TimeSpan CapacityWait = TimeSpan.FromSeconds(1);

    private enum CommandKind
    {
        Reset,
        SetFormat,
        SetDevice,
        Decode,
        Stop,
    }

    private readonly record struct Command(
        CommandKind Kind,
        VideoFormat? Format = null,
        VideoAccessUnit? Unit = null,
        ID3D11Device? Device = null,
        bool IsNewFrame = false);

    private readonly record struct Submission(long Ticket, long FrameId, int Band);

    private sealed class PendingFrame(long id, double arrival, double capture, double? composed, int bands)
    {
        public long Id { get; } = id;
        public double Arrival { get; set; } = arrival;
        public double Capture { get; } = capture;
        public double? Composed { get; } = composed;
        public int SubmittedMask { get; set; }
        public bool Ended { get; set; }
        public int Remaining { get; set; }
        public long[] LatestTickets { get; } = new long[bands];
        public VideoImage?[] Strips { get; } = new VideoImage?[bands];

        public void Release()
        {
            for (int i = 0; i < Strips.Length; i++)
            {
                Strips[i]?.Release();
                Strips[i] = null;
            }
        }
    }

    private readonly Action<DecodedVideoFrame> _output;
    private readonly Action _requestKeyframe;
    private readonly Action<bool, Exception> _unsupported;

    private readonly object _queueLock = new();
    private readonly Queue<Command> _commands = new();
    private readonly Thread _worker;
    private int _queuedUnits;
    private int _queuedFrames;
    private long _lastQueuedFrameId;
    private bool _stopped;

    private VideoTexturePool? _texturePool;
    private NativeVideoDecoder? _session;
    private byte[]? _parameterSets;
    private VideoFormat? _format;
    private bool _waitingForSync = true;
    private long _nextTicket;
    private readonly Queue<Submission> _inFlight = new();
    private readonly List<PendingFrame> _pending = [];
    private VideoImage?[] _base = [];
    private long? _lastSubmittedFrameId;
    private bool _lastSubmissionEnded = true;
    private int _rejections;
    private bool _reportedUnsupported;

    private int Bands => _format?.Bands ?? 1;
    private bool IsHDR => _format?.IsHDR ?? false;

    public VideoDecoder(
        Action<DecodedVideoFrame> output,
        Action requestKeyframe,
        Action<bool, Exception> unsupported,
        ID3D11Device? device = null)
    {
        _output = output;
        _requestKeyframe = requestKeyframe;
        _unsupported = unsupported;
        if (device != null)
        {
            _texturePool = new VideoTexturePool(device.QueryInterface<ID3D11Device>());
        }
        _worker = new Thread(WorkerLoop)
        {
            Name = "VideoDecoder",
            IsBackground = true,
        };
        _worker.Start();
    }

    public void SetDevice(ID3D11Device? device)
    {
        ID3D11Device? owned = device?.QueryInterface<ID3D11Device>();
        if (!Enqueue(new Command(CommandKind.SetDevice, Device: owned)))
        {
            owned?.Dispose();
        }
    }

    public void Reset() => Enqueue(new Command(CommandKind.Reset));

    public void SetFormat(VideoFormat format) => Enqueue(new Command(CommandKind.SetFormat, Format: format));

    public void Decode(VideoAccessUnit unit)
    {
        lock (_queueLock)
        {
            if (_stopped)
            {
                return;
            }
            bool newFrame = unit.FrameID != _lastQueuedFrameId;
            DateTime deadline = DateTime.UtcNow + CapacityWait;
            while (Thread.CurrentThread != _worker
                && !_stopped
                && (_queuedUnits >= MaxQueuedUnits || (newFrame && _queuedFrames >= MaxQueuedFrames)))
            {
                TimeSpan remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }
                Monitor.Wait(_queueLock, remaining);
            }
            if (_stopped)
            {
                return;
            }
            _queuedUnits++;
            if (newFrame)
            {
                _queuedFrames++;
            }
            _lastQueuedFrameId = unit.FrameID;
            _commands.Enqueue(new Command(CommandKind.Decode, Unit: unit, IsNewFrame: newFrame));
            Monitor.PulseAll(_queueLock);
        }
    }

    public void Dispose()
    {
        lock (_queueLock)
        {
            if (_stopped)
            {
                return;
            }
            _stopped = true;
            _commands.Enqueue(new Command(CommandKind.Stop));
            Monitor.PulseAll(_queueLock);
        }
        if (Thread.CurrentThread != _worker)
        {
            _worker.Join();
        }
    }

    private bool Enqueue(Command command)
    {
        lock (_queueLock)
        {
            if (_stopped)
            {
                return false;
            }
            _commands.Enqueue(command);
            Monitor.PulseAll(_queueLock);
            return true;
        }
    }

    private void WorkerLoop()
    {
        while (true)
        {
            Command command;
            lock (_queueLock)
            {
                while (_commands.Count == 0)
                {
                    Monitor.Wait(_queueLock);
                }
                command = _commands.Dequeue();
            }

            if (command.Kind == CommandKind.Stop)
            {
                InvalidateSession();
                _texturePool?.Dispose();
                _texturePool = null;
                return;
            }
            try
            {
                switch (command.Kind)
                {
                    case CommandKind.Reset:
                        InvalidateSession();
                        _parameterSets = null;
                        _format = null;
                        break;
                    case CommandKind.SetFormat:
                        ApplyFormat(command.Format!);
                        break;
                    case CommandKind.SetDevice:
                        ApplyDevice(command.Device);
                        break;
                    case CommandKind.Decode:
                        Submit(command.Unit!);
                        break;
                }
            }
            catch (Exception ex)
            {
                InvalidateSession();
                ReportUnsupported(ex);
            }
            finally
            {
                if (command.Kind == CommandKind.Decode)
                {
                    lock (_queueLock)
                    {
                        _queuedUnits--;
                        if (command.IsNewFrame)
                        {
                            _queuedFrames--;
                        }
                        Monitor.PulseAll(_queueLock);
                    }
                }
            }
        }
    }

    private void ApplyDevice(ID3D11Device? device)
    {
        if ((_texturePool?.DevicePointer ?? 0) == (device?.NativePointer ?? 0))
        {
            device?.Dispose();
            return;
        }
        InvalidateSession();
        _texturePool?.Dispose();
        _texturePool = device != null ? new VideoTexturePool(device) : null;
        if (_texturePool != null)
        {
            _requestKeyframe();
        }
    }

    private void ApplyFormat(VideoFormat format)
    {
        bool changed = _format is not { } current
            || format.Codec != current.Codec
            || format.IsHDR != current.IsHDR
            || format.Bands != current.Bands
            || format.CanvasHeight != current.CanvasHeight
            || format.ParameterSets.Count != current.ParameterSets.Count
            || format.ParameterSets.Zip(current.ParameterSets).Any(sets => !sets.First.AsSpan().SequenceEqual(sets.Second));
        if (!changed && _parameterSets != null)
        {
            return;
        }
        if (changed)
        {
            _rejections = 0;
            _reportedUnsupported = false;
        }
        InvalidateSession();
        _format = format;
        _parameterSets = null;
        if ((format.Bands != 1 && format.Bands != 4) || (format.Bands != 1 && format.CanvasHeight <= 0))
        {
            ReportUnsupported(new InvalidOperationException("the video stream has an invalid band layout"));
            return;
        }
        byte[][] parameterSets = format.ParameterSets.Where(set => set.Length > 0).ToArray();
        if (parameterSets.Length == 0)
        {
            ReportUnsupported(new InvalidOperationException($"the {format.Codec.ToString().ToUpperInvariant()} stream came without parameter sets"));
            return;
        }
        byte[] buffer = new byte[parameterSets.Sum(set => 4 + set.Length)];
        int offset = 0;
        foreach (byte[] set in parameterSets)
        {
            BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(offset), set.Length);
            set.CopyTo(buffer, offset + 4);
            offset += 4 + set.Length;
        }
        _parameterSets = buffer;
    }

    private void Submit(VideoAccessUnit unit)
    {
        DropLostDevice();
        if (unit.Discontinuity)
        {
            InvalidateSession();
        }
        if (_waitingForSync && !unit.IsSync)
        {
            if (unit.Discontinuity)
            {
                _requestKeyframe();
            }
            return;
        }
        if (_parameterSets == null || _format == null)
        {
            return;
        }

        int bands = Bands;
        int fullMask = (1 << bands) - 1;
        if (unit.Bands != bands
            || unit.Band < 0
            || unit.Band >= bands
            || unit.FrameID <= 0
            || unit.ChangedBands <= 0
            || (unit.ChangedBands & ~fullMask) != 0
            || (unit.ChangedBands & (1 << unit.Band)) == 0
            || unit.Data.Length == 0)
        {
            Recover();
            return;
        }

        if (_session == null)
        {
            int codec = _format.Codec == VideoCodec.H264 ? NativeAv.CodecH264 : NativeAv.CodecHevc;
            int status = NativeVideoDecoder.Create(codec, _texturePool?.DevicePointer ?? 0, _parameterSets, requireHardware: false, out NativeVideoDecoder session);
            if (status != NativeAv.Ok)
            {
                session.Dispose();
                ReportUnsupported(new InvalidOperationException($"ssav_video_decoder_create failed: {NativeAv.DescribeStatus(status)}"));
                return;
            }
            _session = session;
        }

        if (_inFlight.Count >= MaxInFlight)
        {
            Rejected(new InvalidOperationException($"the decoder produced no frame for {_inFlight.Count} access units"));
            return;
        }

        if (_lastSubmittedFrameId != unit.FrameID)
        {
            if (_lastSubmittedFrameId is long previous
                && (!_lastSubmissionEnded || previous == long.MaxValue || unit.FrameID != previous + 1))
            {
                Recover();
                return;
            }
            if (_pending.Count >= MaxPendingFrames)
            {
                Recover();
                return;
            }
            _pending.Add(new PendingFrame(unit.FrameID, unit.Arrival, unit.PresentationTime, unit.Composed, bands));
            _lastSubmittedFrameId = unit.FrameID;
            _lastSubmissionEnded = false;
        }

        PendingFrame? frame = _pending.Count > 0 ? _pending[^1] : null;
        if (_lastSubmissionEnded || frame == null || frame.Id != unit.FrameID)
        {
            Recover();
            return;
        }

        frame.SubmittedMask |= 1 << unit.Band;
        frame.Arrival = Math.Max(frame.Arrival, unit.Arrival);
        if (unit.ChangedBands != frame.SubmittedMask)
        {
            Recover();
            return;
        }

        long ticket = ++_nextTicket;
        frame.Remaining++;
        frame.LatestTickets[unit.Band] = ticket;
        frame.Ended = unit.FrameEnd;
        _lastSubmissionEnded = unit.FrameEnd;
        _inFlight.Enqueue(new Submission(ticket, unit.FrameID, unit.Band));

        if (_waitingForSync)
        {
            _waitingForSync = false;
            ReleaseBase();
            _base = new VideoImage?[bands];
        }

        int decodeStatus = _session.Decode(unit.Data, out SsavVideoFrame rawFrame);
        if (decodeStatus == NativeAv.NeedMoreData)
        {
            return;
        }
        if (decodeStatus != NativeAv.Ok)
        {
            if (!DropLostDevice())
            {
                Rejected(new InvalidOperationException($"ssav_video_decoder_decode failed: {NativeAv.DescribeStatus(decodeStatus)}"));
            }
            return;
        }

        VideoImage? image;
        try
        {
            image = MaterializeImage(in rawFrame);
        }
        catch (SharpGenException ex)
        {
            if (!DropLostDevice())
            {
                Rejected(ex);
            }
            return;
        }
        if (image == null)
        {
            Rejected(new InvalidOperationException(
                $"the decoder produced an undrawable {rawFrame.Width}x{rawFrame.Height} frame (DXGI format {(Format)rawFrame.DxgiFormat})"));
            return;
        }
        Complete(image);
    }

    private void Complete(VideoImage image)
    {
        if (!_inFlight.TryDequeue(out Submission submission)
            || _pending.Find(pending => pending.Id == submission.FrameId) is not { } frame)
        {
            image.Release();
            Recover();
            return;
        }

        _rejections = 0;
        frame.Remaining--;
        if (frame.LatestTickets[submission.Band] == submission.Ticket)
        {
            frame.Strips[submission.Band]?.Release();
            frame.Strips[submission.Band] = image;
        }
        else
        {
            image.Release();
        }

        while (_pending.Count > 0 && _pending[0].Ended && _pending[0].Remaining == 0)
        {
            PendingFrame completed = _pending[0];
            _pending.RemoveAt(0);
            try
            {
                if (!PublishFrame(completed))
                {
                    Recover();
                    return;
                }
            }
            finally
            {
                completed.Release();
            }
        }
    }

    private bool PublishFrame(PendingFrame frame)
    {
        int bands = Bands;
        if (_base.Length != bands)
        {
            return false;
        }
        for (int band = 0; band < bands; band++)
        {
            if ((frame.SubmittedMask & (1 << band)) == 0)
            {
                continue;
            }
            if (frame.Strips[band] is not { } strip)
            {
                return false;
            }
            _base[band]?.Release();
            _base[band] = strip;
            frame.Strips[band] = null;
        }

        if (Array.Exists(_base, strip => strip == null))
        {
            return true;
        }
        VideoImage first = _base[0]!;
        if (first.Width <= 0 || first.Height <= 0 || Array.Exists(_base, strip => strip!.Width != first.Width || strip.Height != first.Height))
        {
            return false;
        }

        VideoImage[] strips = Array.ConvertAll(_base, strip => strip!.Retain());
        int canvasHeight = bands == 1 ? first.Height : _format!.CanvasHeight;
        _output(new DecodedVideoFrame(strips, canvasHeight, new FrameTiming(frame.Arrival, frame.Capture, frame.Composed)));
        return true;
    }

    private bool DropLostDevice()
    {
        if (_texturePool == null || !_texturePool.IsDeviceLost)
        {
            return false;
        }
        LibsharingLog.Error("the D3D11 device of the video decoder was lost");
        Recover();
        _texturePool.Dispose();
        _texturePool = null;
        return true;
    }

    private VideoImage? MaterializeImage(in SsavVideoFrame raw)
    {
        VideoTransfer transfer = raw.AvColorTrc switch
        {
            NativeAv.ColorTrcSmpte2084 => VideoTransfer.Pq,
            NativeAv.ColorTrcAribStdB67 => VideoTransfer.Hlg,
            NativeAv.ColorTrcReserved0 or NativeAv.ColorTrcUnspecified => IsHDR ? VideoTransfer.Pq : VideoTransfer.Srgb,
            _ => VideoTransfer.Srgb,
        };
        VideoPrimaries primaries = raw.AvColorPrimaries switch
        {
            NativeAv.ColorPrimariesBt2020 => VideoPrimaries.Bt2020,
            NativeAv.ColorPrimariesSmpte431 or NativeAv.ColorPrimariesSmpte432 => VideoPrimaries.DisplayP3,
            NativeAv.ColorPrimariesBt709
                or NativeAv.ColorPrimariesBt470M
                or NativeAv.ColorPrimariesBt470Bg
                or NativeAv.ColorPrimariesSmpte170M
                or NativeAv.ColorPrimariesSmpte240M => VideoPrimaries.Srgb,
            NativeAv.ColorPrimariesReserved0 or NativeAv.ColorPrimariesUnspecified => IsHDR ? VideoPrimaries.DisplayP3 : VideoPrimaries.Srgb,
            _ => VideoPrimaries.DisplayP3,
        };

        if (raw.D3D11Texture != 0)
        {
            return ScreenRenderer.CanDrawHardwareFormat((Format)raw.DxgiFormat)
                ? _texturePool?.CopyHardwareFrame(in raw, transfer, primaries)
                : null;
        }

        int bytesPerSample = raw.BitDepth > 8 ? 2 : 1;
        var planes = new VideoImage.PlaneLayout[raw.PlaneCount];
        int totalSize = 0;
        for (int i = 0; i < planes.Length; i++)
        {
            int width = i == 0 ? raw.Width : -(-raw.Width >> raw.ChromaShiftX);
            int height = i == 0 ? raw.Height : -(-raw.Height >> raw.ChromaShiftY);
            int stride = checked((width * bytesPerSample + 63) & ~63);
            planes[i] = new VideoImage.PlaneLayout(totalSize, stride, width, height);
            totalSize = checked(totalSize + stride * height);
        }

        byte* buffer = (byte*)NativeMemory.AlignedAlloc((nuint)totalSize, 64);
        for (int i = 0; i < planes.Length; i++)
        {
            VideoImage.PlaneLayout plane = planes[i];
            byte* source = (byte*)raw.Planes[i];
            int sourceStride = raw.Strides[i];
            long rowBytes = (long)plane.Width * bytesPerSample;
            for (int row = 0; row < plane.Height; row++)
            {
                Buffer.MemoryCopy(source + (long)row * sourceStride, buffer + plane.Offset + (long)row * plane.Stride, rowBytes, rowBytes);
            }
        }
        return new VideoImage(in raw, transfer, primaries, null, null, (nint)buffer, planes);
    }

    private void Recover()
    {
        InvalidateSession();
        _requestKeyframe();
    }

    private void Rejected(Exception error)
    {
        LibsharingLog.Error($"NativeAv rejected a video frame: {error.Message}");
        _rejections++;
        Recover();
        if (_rejections >= RejectionLimit)
        {
            ReportUnsupported(error);
        }
    }

    private void ReportUnsupported(Exception error)
    {
        if (_reportedUnsupported)
        {
            return;
        }
        _reportedUnsupported = true;
        _unsupported(IsHDR, error);
    }

    private void ReleaseBase()
    {
        foreach (VideoImage? image in _base)
        {
            image?.Release();
        }
        _base = [];
    }

    private void InvalidateSession()
    {
        foreach (PendingFrame frame in _pending)
        {
            frame.Release();
        }
        _pending.Clear();
        _inFlight.Clear();
        ReleaseBase();
        _lastSubmittedFrameId = null;
        _lastSubmissionEnded = true;
        _waitingForSync = true;
        _session?.Dispose();
        _session = null;
    }
}
