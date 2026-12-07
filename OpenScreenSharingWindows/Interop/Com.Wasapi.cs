using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static class Wasapi
{
    public const int EDataFlowRender = 0;
    public const int EDataFlowCapture = 1;

    public const int ERoleMultimedia = 1;
    public const int ERoleCommunications = 2;

    public const int ShareModeShared = 0;

    public const uint StreamFlagsEventCallback = 0x00040000;
    public const uint StreamFlagsNoPersist = 0x00080000;
    public const uint StreamFlagsSrcDefaultQuality = 0x08000000;
    public const uint StreamFlagsAutoConvertPcm = 0x80000000;

    public const uint BufferFlagsSilent = 0x2;

    public const int AudclntEDeviceInvalidated = unchecked((int)0x88890004);
    public const int AudclntEResourcesInvalidated = unchecked((int)0x88890026);

    public const ushort WaveFormatExtensibleTag = 0xFFFE;

    public const uint SpeakerFrontLeft = 0x1;
    public const uint SpeakerFrontRight = 0x2;
    public const uint SpeakerFrontCenter = 0x4;

    public static readonly Guid ClsidMMDeviceEnumerator = new("bcde0395-e52f-467c-8e3d-c4579291692e");
    public static readonly Guid IidIAudioClient = new("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2");
    public static readonly Guid IidIAudioRenderClient = new("f294acfc-3146-4483-a7bf-addca7c260e2");
    public static readonly Guid IidIAudioCaptureClient = new("c8adbd64-e71e-48a0-a4de-185c395cd317");
    public static readonly Guid SubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");
    public static readonly Guid SubtypeIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormatEx
{
    public ushort FormatTag;
    public ushort Channels;
    public uint SamplesPerSec;
    public uint AvgBytesPerSec;
    public ushort BlockAlign;
    public ushort BitsPerSample;
    public ushort CbSize;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormatExtensible
{
    public WaveFormatEx Format;
    public ushort ValidBitsPerSample;
    public uint ChannelMask;
    public Guid SubFormat;

    public static WaveFormatExtensible CreateIeeeFloat(int sampleRate, int channels) =>
        Create(sampleRate, channels, sizeof(float), Wasapi.SubtypeIeeeFloat);

    public static WaveFormatExtensible CreatePcm16(int sampleRate, int channels) =>
        Create(sampleRate, channels, sizeof(short), Wasapi.SubtypePcm);

    private static WaveFormatExtensible Create(int sampleRate, int channels, int bytesPerSample, Guid subFormat)
    {
        var channelCount = (ushort)Math.Clamp(channels, 1, 2);
        var blockAlign = (ushort)(channelCount * bytesPerSample);
        var bitsPerSample = (ushort)(bytesPerSample * 8);
        return new WaveFormatExtensible
        {
            Format = new WaveFormatEx
            {
                FormatTag = Wasapi.WaveFormatExtensibleTag,
                Channels = channelCount,
                SamplesPerSec = (uint)sampleRate,
                AvgBytesPerSec = (uint)sampleRate * blockAlign,
                BlockAlign = blockAlign,
                BitsPerSample = bitsPerSample,
                CbSize = 22,
            },
            ValidBitsPerSample = bitsPerSample,
            ChannelMask = channelCount == 1 ? Wasapi.SpeakerFrontCenter : Wasapi.SpeakerFrontLeft | Wasapi.SpeakerFrontRight,
            SubFormat = subFormat,
        };
    }
}

[GeneratedComInterface]
[Guid("a95664d2-9614-4f35-a746-de8db63617e6")]
internal partial interface IMMDeviceEnumerator
{
    [PreserveSig]
    int EnumAudioEndpoints(int dataFlow, uint stateMask, out nint devices);

    IMMDevice GetDefaultAudioEndpoint(int dataFlow, int role);

    [PreserveSig]
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

    void RegisterEndpointNotificationCallback(IMMNotificationClient client);

    [PreserveSig]
    int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[GeneratedComInterface]
[Guid("7991eec9-7e89-4d85-8390-6c703cec60c0")]
internal partial interface IMMNotificationClient
{
    [PreserveSig]
    int OnDeviceStateChanged(nint deviceId, uint newState);

    [PreserveSig]
    int OnDeviceAdded(nint deviceId);

    [PreserveSig]
    int OnDeviceRemoved(nint deviceId);

    [PreserveSig]
    int OnDefaultDeviceChanged(int dataFlow, int role, nint defaultDeviceId);

    [PreserveSig]
    int OnPropertyValueChanged(nint deviceId, PropertyKey key);
}

[GeneratedComInterface]
[Guid("d666063f-1587-4e43-81f1-b948e807363f")]
internal partial interface IMMDevice
{
    nint Activate(in Guid iid, uint context, nint activationParams);

    [PreserveSig]
    int OpenPropertyStore(uint access, out nint properties);

    [PreserveSig]
    int GetId(out nint id);

    [PreserveSig]
    int GetState(out uint state);
}

[GeneratedComInterface]
[Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2")]
internal unsafe partial interface IAudioClient
{
    void Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, WaveFormatExtensible* format, Guid* sessionGuid);

    uint GetBufferSize();

    [PreserveSig]
    int GetStreamLatency(out long latency);

    [PreserveSig]
    int GetCurrentPadding(out uint paddingFrames);

    [PreserveSig]
    int IsFormatSupported(int shareMode, void* format, void** closestMatch);

    [PreserveSig]
    int GetMixFormat(out WaveFormatEx* format);

    [PreserveSig]
    int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);

    void Start();

    [PreserveSig]
    int Stop();

    [PreserveSig]
    int Reset();

    void SetEventHandle(nint eventHandle);

    nint GetService(in Guid iid);
}

[GeneratedComInterface]
[Guid("f294acfc-3146-4483-a7bf-addca7c260e2")]
internal unsafe partial interface IAudioRenderClient
{
    [PreserveSig]
    int GetBuffer(uint framesRequested, out byte* data);

    [PreserveSig]
    int ReleaseBuffer(uint framesWritten, uint flags);
}

[GeneratedComInterface]
[Guid("c8adbd64-e71e-48a0-a4de-185c395cd317")]
internal unsafe partial interface IAudioCaptureClient
{
    [PreserveSig]
    int GetBuffer(out byte* data, out uint framesToRead, out uint flags, out ulong devicePosition, out ulong qpcPosition);

    [PreserveSig]
    int ReleaseBuffer(uint framesRead);

    [PreserveSig]
    int GetNextPacketSize(out uint framesInNextPacket);
}
