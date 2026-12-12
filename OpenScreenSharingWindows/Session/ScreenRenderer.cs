using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.Interop;
using Microsoft.UI.Xaml.Controls;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation;
using WinRT;
using Box = Vortice.Mathematics.Box;
using Color4 = Vortice.Mathematics.Color4;
using ISwapChainPanelNative = Io.Nekohasekai.ScreenSharing.Interop.ISwapChainPanelNative;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed class ScreenRenderer : IDisposable
{
    public sealed record Frame(
        DisplayPipeline.Snapshot Snapshot,
        Rect ImageRect,
        Size ViewSize,
        float CompositionScaleX,
        float CompositionScaleY,
        float PixelsPerImagePixel,
        float PixelsPerCursorPixel,
        CursorShape? Cursor,
        Rect? CursorRect,
        bool AllowsHdr);

    private enum SampleMode
    {
        Bgra = 0,
        SemiPlanar = 1,
        Planar = 2,
        Ayuv = 3,
        Y410 = 4,
    }

    private readonly record struct HardwareLayout(SampleMode Mode, Format Luma, Format Chroma, int Depth, bool MsbAligned16);

    private readonly record struct OutputSpace(bool Linear, float Scale)
    {
        public static OutputSpace Srgb => new(false, 1.0f);
        public static OutputSpace ScRgb => new(true, 203.0f / 80.0f);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QuadConstants
    {
        public Vector4 Rect;
        public Vector4 TextureRect;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PictureConstants
    {
        public int SampleMode;
        public int InputTransfer;
        public int OutputLinear;
        public int ConvertsColor;

        public float SampleScale;
        public float YScale;
        public float YOffset;
        public float UvScale;

        public float UvOffset;
        public float OutputScale;
        public Vector2 LumaUvMax;

        public Vector2 ChromaUvMax;
        public Vector2 Padding;

        public Vector4 YuvRow0;
        public Vector4 YuvRow1;
        public Vector4 YuvRow2;

        public Vector4 PrimariesRow0;
        public Vector4 PrimariesRow1;
        public Vector4 PrimariesRow2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorConstants
    {
        public int OutputLinear;
        public float OutputScale;
        public Vector2 Padding;
    }

    private readonly record struct PreparedImage(
        ID3D11ShaderResourceView Plane0,
        ID3D11ShaderResourceView? Plane1,
        ID3D11ShaderResourceView? Plane2,
        Rect Rect,
        Vector4 TextureRect,
        PictureConstants Constants);

    private sealed record CursorTexture(PixelBitmap Bitmap, ID3D11Texture2D Texture, ID3D11ShaderResourceView View, bool Mipmapped) : IDisposable
    {
        public void Dispose()
        {
            View.Dispose();
            Texture.Dispose();
        }
    }

    private sealed class PlaneTexture : IDisposable
    {
        private int _width;
        private int _height;
        private Format _format;

        public ID3D11Texture2D? Texture { get; private set; }
        public ID3D11ShaderResourceView? View { get; private set; }

        public bool Ensure(ID3D11Device device, int width, int height, Format format)
        {
            if (View != null && _width == width && _height == height && _format == format)
            {
                return false;
            }
            Dispose();
            Texture = device.CreateTexture2D(Describe(width, height, format, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None));
            View = device.CreateShaderResourceView(Texture, new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2D, format, 0, 1));
            (_width, _height, _format) = (width, height, format);
            return true;
        }

        public void Dispose()
        {
            View?.Dispose();
            Texture?.Dispose();
            View = null;
            Texture = null;
        }
    }

    private sealed record ShaderBytecode(byte[] Quad, byte[] Picture, byte[] Cursor, byte[] MaskedCursor, byte[] CursorInversion);

    private static ReadOnlySpan<byte> HlslSource => """
        cbuffer QuadConstants : register(b0)
        {
            float4 Rect;
            float4 TextureRect;
        };

        cbuffer PictureConstants : register(b0)
        {
            int SampleMode;
            int InputTransfer;
            int OutputLinear;
            int ConvertsColor;

            float SampleScale;
            float YScale;
            float YOffset;
            float UvScale;

            float UvOffset;
            float OutputScale;
            float2 LumaUvMax;

            float2 ChromaUvMax;
            float2 PicturePadding;

            float4 YuvRow0;
            float4 YuvRow1;
            float4 YuvRow2;

            float4 PrimariesRow0;
            float4 PrimariesRow1;
            float4 PrimariesRow2;
        };

        cbuffer CursorConstants : register(b0)
        {
            int CursorOutputLinear;
            float CursorOutputScale;
            float2 CursorPadding;
        };

        Texture2D<float4> Tex0 : register(t0);
        Texture2D<float4> Tex1 : register(t1);
        Texture2D<float4> Tex2 : register(t2);
        SamplerState Samp0 : register(s0);

        struct VSOut
        {
            float4 Position : SV_Position;
            float2 TexCoord : TEXCOORD0;
        };

        static const float SdrWhite = 203.0 / 10000.0;

        float3 ApplyMatrix3(float4 r0, float4 r1, float4 r2, float3 v)
        {
            return float3(dot(r0.xyz, v), dot(r1.xyz, v), dot(r2.xyz, v));
        }

        float3 SrgbDecode(float3 encoded)
        {
            float3 clamped = max(encoded, 0.0);
            float3 low = clamped / 12.92;
            float3 high = pow(abs((clamped + 0.055) / 1.055), 2.4);
            return (encoded <= 0.04045) ? low : high;
        }

        float3 SrgbEncode(float3 linearVal)
        {
            float3 clamped = max(linearVal, 0.0);
            float3 low = clamped * 12.92;
            float3 high = 1.055 * pow(abs(clamped), 1.0 / 2.4) - 0.055;
            return (clamped <= 0.0031308) ? low : high;
        }

        float3 PqDecode(float3 encoded)
        {
            float3 p = pow(abs(max(encoded, 0.0)), 1.0 / 78.84375);
            float3 num = max(p - 0.8359375, 0.0);
            float3 den = max(18.8515625 - 18.6875 * p, 1e-6);
            return pow(abs(num / den), 1.0 / 0.1593017578125);
        }

        float3 HlgDecode(float3 encoded)
        {
            float3 clamped = max(encoded, 0.0);
            float3 low = clamped * clamped / 3.0;
            float3 high = (exp((clamped - 0.55991073) / 0.17883277) + 0.28466892) / 12.0;
            return (clamped < 0.5) ? low : high;
        }

        VSOut QuadVS(uint vertexId : SV_VertexID)
        {
            float2 corner = float2(vertexId & 1, vertexId >> 1);
            VSOut output;
            output.Position = float4(lerp(Rect.xy, Rect.zw, corner), 0.0, 1.0);
            output.TexCoord = lerp(TextureRect.xy, TextureRect.zw, corner);
            return output;
        }

        float4 PicturePS(VSOut input) : SV_Target
        {
            float2 uvLuma = min(input.TexCoord, LumaUvMax);
            float3 color;

            if (SampleMode == 0)
            {
                color = Tex0.Sample(Samp0, uvLuma).rgb;
            }
            else
            {
                float3 rawYuv;
                if (SampleMode == 1)
                {
                    float2 uvChroma = min(input.TexCoord, ChromaUvMax);
                    float y = Tex0.Sample(Samp0, uvLuma).r;
                    float2 uv = Tex1.Sample(Samp0, uvChroma).rg;
                    rawYuv = float3(y, uv.x, uv.y) * SampleScale;
                }
                else if (SampleMode == 2)
                {
                    float2 uvChroma = min(input.TexCoord, ChromaUvMax);
                    float y = Tex0.Sample(Samp0, uvLuma).r;
                    float u = Tex1.Sample(Samp0, uvChroma).r;
                    float v = Tex2.Sample(Samp0, uvChroma).r;
                    rawYuv = float3(y, u, v) * SampleScale;
                }
                else if (SampleMode == 3)
                {
                    float4 s = Tex0.Sample(Samp0, uvLuma);
                    rawYuv = float3(s.b, s.g, s.r) * SampleScale;
                }
                else
                {
                    float4 s = Tex0.Sample(Samp0, uvLuma);
                    rawYuv = float3(s.g, s.r, s.b) * SampleScale;
                }

                float3 yuv = float3(
                    rawYuv.x * YScale + YOffset,
                    rawYuv.y * UvScale + UvOffset,
                    rawYuv.z * UvScale + UvOffset);
                color = saturate(ApplyMatrix3(YuvRow0, YuvRow1, YuvRow2, yuv));
            }

            if (ConvertsColor != 0)
            {
                float3 linearRgb;
                if (InputTransfer == 1)
                {
                    linearRgb = PqDecode(color) / SdrWhite;
                }
                else if (InputTransfer == 2)
                {
                    linearRgb = pow(abs(HlgDecode(color)), 1.2) * (1000.0 / 203.0);
                }
                else
                {
                    linearRgb = SrgbDecode(color);
                }
                linearRgb = max(ApplyMatrix3(PrimariesRow0, PrimariesRow1, PrimariesRow2, linearRgb), 0.0);
                color = OutputLinear != 0 ? linearRgb * OutputScale : SrgbEncode(min(linearRgb, 1.0));
            }

            return float4(color, 1.0);
        }

        float4 CursorPS(VSOut input) : SV_Target
        {
            float4 color = Tex0.Sample(Samp0, input.TexCoord);
            if (CursorOutputLinear == 0 || color.a <= 0.0)
            {
                return color;
            }
            return float4(SrgbDecode(color.rgb / color.a) * CursorOutputScale * color.a, color.a);
        }

        float4 MaskedCursorPS(VSOut input) : SV_Target
        {
            float inv = Tex1.Sample(Samp0, input.TexCoord).r;
            return Tex0.Sample(Samp0, input.TexCoord) * (1.0 - inv);
        }

        float4 CursorInversionPS(VSOut input) : SV_Target
        {
            float inv = Tex1.Sample(Samp0, input.TexCoord).r;
            return float4(inv, inv, inv, inv);
        }
        """u8;

    private static readonly Lazy<ShaderBytecode> Shaders = new(() => new ShaderBytecode(
        CompileShader("QuadVS", "vs_5_0"),
        CompileShader("PicturePS", "ps_5_0"),
        CompileShader("CursorPS", "ps_5_0"),
        CompileShader("MaskedCursorPS", "ps_5_0"),
        CompileShader("CursorInversionPS", "ps_5_0")));

    private static readonly Matrix4x4 XyzToSrgb = Invert(Primaries(0.4124564f, 0.3575761f, 0.1804375f, 0.2126729f, 0.7151522f, 0.0721750f, 0.0193339f, 0.1191920f, 0.9503041f));
    private static readonly Matrix4x4 DisplayP3ToSrgb = XyzToSrgb * Primaries(0.4865709f, 0.2656677f, 0.1982173f, 0.2289746f, 0.6917385f, 0.0792869f, 0.0f, 0.0451134f, 1.0439444f);
    private static readonly Matrix4x4 Bt2020ToSrgb = XyzToSrgb * Primaries(0.6369580f, 0.1446169f, 0.1688810f, 0.2627002f, 0.6779981f, 0.0593017f, 0.0f, 0.0280727f, 1.0609851f);

    private static readonly ID3D11ShaderResourceView[] NoShaderResources = new ID3D11ShaderResourceView[3];

    private const uint D3DCompileOptimizationLevel3 = 1 << 15;
    private const int MaxCachedCursorTextures = 4;
    private const int PresentationPollMilliseconds = 8;
    private const double PresentationTimeout = 1.0;
    private const int RebuildAfterFailures = 3;
    private const double FailureTimeout = 5.0;
    private const int DxgiErrorDeviceRemoved = unchecked((int)0x887A0005);
    private const int DxgiErrorDeviceHung = unchecked((int)0x887A0006);
    private const int DxgiErrorDeviceReset = unchecked((int)0x887A0007);
    private const int DxgiErrorWasStillDrawing = unchecked((int)0x887A000A);

    private readonly record struct PendingPresentation(uint PresentCount, double Submitted, Action<double> Presented);

    private readonly object _renderLock = new();
    private readonly Action<ID3D11Device> _deviceChanged;
    private readonly Action<Exception> _failed;
    private readonly Timer _presentationTimer;
    private readonly List<PendingPresentation> _pendingPresentations = [];
    private readonly List<PreparedImage> _images = [];
    private readonly List<ID3D11ShaderResourceView> _transientViews = [];
    private readonly List<PlaneTexture> _softwarePlanes = [];
    private readonly List<CursorTexture> _cursorTextures = [];
    private readonly PlaneTexture _framebufferTexture = new();
    private FramebufferVersion? _framebufferVersion;

    private ID3D11Device _device;
    private ID3D11DeviceContext _context;
    private ID3D11DeviceContext1 _context1;
    private ID3D11Multithread? _multithread;
    private ID3D11VertexShader _quadVs;
    private ID3D11PixelShader _picturePs;
    private ID3D11PixelShader _cursorPs;
    private ID3D11PixelShader _maskedCursorPs;
    private ID3D11PixelShader _cursorInversionPs;
    private ID3D11Buffer _quadConstantBuffer;
    private ID3D11Buffer _pictureConstantBuffer;
    private ID3D11Buffer _cursorConstantBuffer;
    private ID3D11SamplerState _linearSampler;
    private ID3D11SamplerState _nearestSampler;
    private ID3D11SamplerState _mipmappedSampler;
    private ID3D11BlendState _opaqueBlendState;
    private ID3D11BlendState _premultipliedBlendState;
    private ID3D11BlendState _xorInversionBlendState;
    private ID3D11RasterizerState _rasterizerState;

    private SwapChainPanel? _panel;
    private IDXGISwapChain2? _swapChain;
    private ID3D11RenderTargetView? _backBufferView;
    private ID3D11Texture2D? _backBuffer;
    private int _swapChainWidth;
    private int _swapChainHeight;
    private Format _swapChainFormat = Format.Unknown;
    private float _swapChainScaleX;
    private float _swapChainScaleY;
    private bool _hdrUnavailable;
    private nint _frameLatencyWaitable;
    private bool _frameLatencyAcquired;

    private volatile bool _deviceLost;
    private bool _disposed;
    private double? _failingSince;
    private int _consecutiveFailures;
    private bool _rebuiltWhileFailing;

    public ScreenRenderer(Action<ID3D11Device> deviceChanged, Action<Exception> failed)
    {
        _deviceChanged = deviceChanged;
        _failed = failed;
        try
        {
            CreateDeviceResourcesLocked();
        }
        catch
        {
            ReleaseDeviceResourcesLocked();
            throw;
        }
        _presentationTimer = new Timer(_ =>
        {
            lock (_renderLock)
            {
                if (!_disposed)
                {
                    ResolvePresentationsLocked();
                }
            }
        });
    }

    public ID3D11Device? Device => _deviceLost ? null : _device;

    private bool IsHdr => _swapChainFormat == Format.R16G16B16A16_Float;

    internal static bool CanDrawHardwareFormat(Format format) => LayoutOf(format) is not null;

    public void AttachSwapChainPanel(SwapChainPanel? panel)
    {
        lock (_renderLock)
        {
            if (_disposed || ReferenceEquals(_panel, panel))
            {
                return;
            }
            DestroySwapChainLocked();
            _panel = panel;
            _hdrUnavailable = false;
        }
    }

    public bool Render(Frame frame, Action<double>? presented = null, Action? failed = null)
    {
        lock (_renderLock)
        {
            if (_disposed || _deviceLost || _panel is not { } panel || frame.ViewSize.Width <= 0 || frame.ViewSize.Height <= 0)
            {
                return false;
            }

            ScreenImage? image = frame.Snapshot.Image;
            bool wantsHdr = frame.AllowsHdr && image is { Strips: [{ Transfer: not VideoTransfer.Srgb }, ..] };
            float scaleX = frame.CompositionScaleX > 0 ? frame.CompositionScaleX : 1.0f;
            float scaleY = frame.CompositionScaleY > 0 ? frame.CompositionScaleY : 1.0f;
            int pixelWidth = Math.Max(1, (int)MathF.Round((float)frame.ViewSize.Width * scaleX));
            int pixelHeight = Math.Max(1, (int)MathF.Round((float)frame.ViewSize.Height * scaleY));
            double pixelsPerDipX = pixelWidth / frame.ViewSize.Width;
            double pixelsPerDipY = pixelHeight / frame.ViewSize.Height;
            Rect imageRect = frame.ImageRect;
            if (MathF.Abs(frame.PixelsPerImagePixel - 1.0f) < 0.001f)
            {
                imageRect = new Rect(
                    Math.Round(imageRect.Left * pixelsPerDipX) / pixelsPerDipX,
                    Math.Round(imageRect.Top * pixelsPerDipY) / pixelsPerDipY,
                    Math.Round(imageRect.Width * pixelsPerDipX) / pixelsPerDipX,
                    Math.Round(imageRect.Height * pixelsPerDipY) / pixelsPerDipY);
            }

            ResolvePresentationsLocked();

            bool drewImage;
            Exception? error = null;
            _multithread?.Enter();
            try
            {
                if (!EnsureSwapChainLocked(panel, pixelWidth, pixelHeight, scaleX, scaleY, wantsHdr))
                {
                    throw new InvalidOperationException("create the swap chain");
                }
                if (!_frameLatencyAcquired && _frameLatencyWaitable != 0)
                {
                    if (Win32.WaitForSingleObject(_frameLatencyWaitable, 0) != Win32.WaitObject0)
                    {
                        return false;
                    }
                    _frameLatencyAcquired = true;
                }

                OutputSpace output = IsHdr ? OutputSpace.ScRgb : OutputSpace.Srgb;
                if (!PrepareImageLocked(image, imageRect, output))
                {
                    failed?.Invoke();
                    return false;
                }

                CursorShape? cursor = frame.Cursor;
                ID3D11ShaderResourceView? cursorView = null;
                ID3D11ShaderResourceView? inversionView = null;
                if (cursor != null && frame.CursorRect != null)
                {
                    cursorView = CursorViewLocked(cursor.Image, mipmapped: cursor.Scale > 1.0);
                    inversionView = cursor.Inversion is { } inversion ? CursorViewLocked(inversion, mipmapped: false) : null;
                }

                BeginPassLocked(_backBufferView!, pixelWidth, pixelHeight);
                DrawImagesLocked(SelectSampler(frame.PixelsPerImagePixel), frame.ViewSize);
                if (cursor != null && frame.CursorRect is { } cursorRect && cursorView != null)
                {
                    ID3D11SamplerState sampler = cursor.Scale > 1.0 ? _mipmappedSampler : SelectSampler(frame.PixelsPerCursorPixel);
                    DrawCursorLocked(cursorRect, cursorView, inversionView, sampler, frame.ViewSize, output);
                }
                drewImage = _images.Count > 0;
            }
            catch (Exception ex)
            {
                error = ex;
                drewImage = false;
            }
            finally
            {
                EndPassLocked();
                _multithread?.Leave();
            }
            if (error != null)
            {
                RecoverFromFailureLocked(error, deviceRemoved: false, failed);
                return false;
            }

            Result result;
            try
            {
                result = _swapChain!.Present(1, PresentFlags.None);
            }
            catch (Exception ex)
            {
                RecoverFromFailureLocked(ex, deviceRemoved: false, failed);
                return false;
            }
            if (result.Failure)
            {
                RecoverFromFailureLocked(
                    new InvalidOperationException($"IDXGISwapChain::Present failed (0x{result.Code:X8})"),
                    deviceRemoved: result.Code is DxgiErrorDeviceRemoved or DxgiErrorDeviceHung or DxgiErrorDeviceReset,
                    failed);
                return false;
            }
            _failingSince = null;
            _consecutiveFailures = 0;
            _rebuiltWhileFailing = false;
            _frameLatencyAcquired = false;
            if (drewImage && presented != null)
            {
                uint presentCount;
                try
                {
                    presentCount = _swapChain.LastPresentCount;
                }
                catch (SharpGenException)
                {
                    presented(MonotonicClock.Now);
                    return true;
                }
                _pendingPresentations.Add(new PendingPresentation(presentCount, MonotonicClock.Now, presented));
                _presentationTimer.Change(PresentationPollMilliseconds, Timeout.Infinite);
            }
            return true;
        }
    }

    public async Task<PixelBitmap?> ReadPixelsAsync(ScreenImage image, int width, int height)
    {
        ID3D11Device device;
        ID3D11Texture2D? staging;
        lock (_renderLock)
        {
            if (_disposed || _deviceLost)
            {
                return null;
            }
            device = _device;
            staging = DrawOffscreenLocked(image, width, height);
        }
        if (staging == null)
        {
            return null;
        }
        using (staging)
        {
            while (true)
            {
                lock (_renderLock)
                {
                    if (_disposed || !ReferenceEquals(_device, device))
                    {
                        return null;
                    }
                    _multithread?.Enter();
                    try
                    {
                        Result result = _context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.DoNotWait, out MappedSubresource mapped);
                        if (result.Code != DxgiErrorWasStillDrawing)
                        {
                            result.CheckError();
                            try
                            {
                                return PixelBitmap.Copy(mapped.DataPointer, (int)mapped.RowPitch, width, height);
                            }
                            finally
                            {
                                _context.Unmap(staging, 0);
                            }
                        }
                    }
                    finally
                    {
                        _multithread?.Leave();
                    }
                }
                await Task.Delay(1);
            }
        }
    }

    public void Dispose()
    {
        lock (_renderLock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _presentationTimer.Dispose();
            ReleaseDeviceResourcesLocked();
            _panel = null;
        }
    }

    private void RecoverFromFailureLocked(Exception error, bool deviceRemoved, Action? failed)
    {
        double now = MonotonicClock.Now;
        if (_failingSince is not double failingSince)
        {
            _failingSince = failingSince = now;
            LibsharingLog.Error($"Failed to draw the screen: {error.Message}");
        }
        _consecutiveFailures++;
        Result removedReason = _device.DeviceRemovedReason;
        deviceRemoved |= removedReason.Failure;
        if (_rebuiltWhileFailing && now - failingSince >= FailureTimeout)
        {
            _deviceLost = true;
            ReleaseDeviceResourcesLocked();
            _failed(error);
            return;
        }
        if (!deviceRemoved && _consecutiveFailures < RebuildAfterFailures)
        {
            failed?.Invoke();
            return;
        }

        LibsharingLog.Warning(deviceRemoved
            ? $"Recreating the D3D11 device after it was removed (0x{removedReason.Code:X8}): {error.Message}"
            : $"Recreating the D3D11 device after {_consecutiveFailures} failed draws: {error.Message}");
        _consecutiveFailures = 0;
        _rebuiltWhileFailing = true;
        ReleaseDeviceResourcesLocked();
        try
        {
            CreateDeviceResourcesLocked();
        }
        catch (Exception ex)
        {
            ReleaseDeviceResourcesLocked();
            _deviceLost = true;
            _failed(ex);
            return;
        }
        _deviceChanged(_device);
        failed?.Invoke();
    }

    private void ResolvePresentationsLocked()
    {
        if (_pendingPresentations.Count == 0)
        {
            return;
        }
        if (_swapChain == null)
        {
            _pendingPresentations.Clear();
            return;
        }
        bool hasStatistics = _swapChain.GetFrameStatistics(out FrameStatistics statistics).Success && statistics.SyncQPCTime > 0;
        double now = MonotonicClock.Now;
        int kept = 0;
        for (int i = 0; i < _pendingPresentations.Count; i++)
        {
            PendingPresentation pending = _pendingPresentations[i];
            if (!hasStatistics)
            {
                pending.Presented(now);
            }
            else if (pending.PresentCount == statistics.PresentCount)
            {
                pending.Presented((double)statistics.SyncQPCTime / Stopwatch.Frequency);
            }
            else if (pending.PresentCount > statistics.PresentCount && now - pending.Submitted < PresentationTimeout)
            {
                _pendingPresentations[kept++] = pending;
            }
        }
        _pendingPresentations.RemoveRange(kept, _pendingPresentations.Count - kept);
        if (kept > 0)
        {
            _presentationTimer.Change(PresentationPollMilliseconds, Timeout.Infinite);
        }
    }

    private ID3D11Texture2D? DrawOffscreenLocked(ScreenImage image, int width, int height)
    {
        _multithread?.Enter();
        try
        {
            if (!PrepareImageLocked(image, new Rect(0, 0, width, height), OutputSpace.Srgb) || _images.Count == 0)
            {
                return null;
            }
            using ID3D11Texture2D target = _device.CreateTexture2D(Describe(width, height, Format.B8G8R8A8_UNorm, BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None));
            using ID3D11RenderTargetView targetView = _device.CreateRenderTargetView(target);
            ID3D11Texture2D staging = _device.CreateTexture2D(Describe(width, height, Format.B8G8R8A8_UNorm, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
            BeginPassLocked(targetView, width, height);
            DrawImagesLocked(_linearSampler, new Size(width, height));
            _context.UnsetRenderTargets();
            _context.CopyResource(staging, target);
            _context.Flush();
            return staging;
        }
        finally
        {
            EndPassLocked();
            _multithread?.Leave();
        }
    }

    private bool PrepareImageLocked(ScreenImage? image, Rect rect, OutputSpace output)
    {
        if (image == null)
        {
            return true;
        }
        if (image.Framebuffer is { } framebuffer)
        {
            PictureConstants constants = BaseConstants(SampleMode.Bgra, VideoTransfer.Srgb, VideoPrimaries.Srgb, output, framebuffer.Width, framebuffer.Height, framebuffer.Width, framebuffer.Height);
            _images.Add(new PreparedImage(UploadFramebufferLocked(framebuffer), null, null, rect, new Vector4(0f, 0f, 1f, 1f), constants));
            return true;
        }

        VideoImage[] strips = image.Strips;
        int stripHeight = strips.Length > 0 ? strips[0].Height : 0;
        if (stripHeight <= 0 || image.Height <= 0 || image.Height > stripHeight * strips.Length)
        {
            return false;
        }
        double height = image.Height;
        for (int band = 0; band < strips.Length; band++)
        {
            int top = band * stripHeight;
            int visible = Math.Min(stripHeight, image.Height - top);
            if (visible <= 0)
            {
                continue;
            }
            Rect bandRect = new(rect.X, rect.Y + rect.Height * (top / height), rect.Width, rect.Height * (visible / height));
            if (!PrepareVideoImageLocked(strips[band], band, Math.Min(visible, strips[band].Height), bandRect, output))
            {
                return false;
            }
        }
        return true;
    }

    private bool PrepareVideoImageLocked(VideoImage image, int band, int visibleHeight, Rect rect, OutputSpace output)
    {
        if (image.Width <= 0 || visibleHeight <= 0)
        {
            return false;
        }

        if (image.Texture is { } texture)
        {
            if (image.DevicePointer != _device.NativePointer || LayoutOf(image.DxgiFormat) is not { } layout)
            {
                return false;
            }
            int textureWidth = Math.Max(image.Width, image.TextureWidth);
            int textureHeight = Math.Max(visibleHeight, image.TextureHeight);
            int depth = layout.Depth > 0 ? layout.Depth : Math.Clamp(image.BitDepth, 10, 16);
            float sampleScale = layout.MsbAligned16 ? 65535.0f / (((1 << depth) - 1) << (16 - depth)) : 1.0f;
            int chromaDivision = layout.Mode == SampleMode.SemiPlanar ? 2 : 1;
            _images.Add(new PreparedImage(
                TransientViewLocked(texture, layout.Luma),
                layout.Chroma == Format.Unknown ? null : TransientViewLocked(texture, layout.Chroma),
                null,
                rect,
                new Vector4(0f, 0f, (float)image.Width / textureWidth, (float)visibleHeight / textureHeight),
                VideoConstants(layout.Mode, image, sampleScale, depth, visibleHeight, textureWidth, textureHeight, chromaDivision, chromaDivision, output)));
            return true;
        }

        nint data = image.SoftwareBaseAddress;
        VideoImage.PlaneLayout[] planes = image.Planes;
        if (data == 0 || planes.Length != 3)
        {
            return false;
        }
        bool wide = image.BitDepth > 8;
        int planarDepth = wide ? Math.Clamp(image.BitDepth, 10, 16) : 8;
        Format format = wide ? Format.R16_UNorm : Format.R8_UNorm;
        _images.Add(new PreparedImage(
            UploadPlaneLocked(band * 3, planes[0], format, data),
            UploadPlaneLocked(band * 3 + 1, planes[1], format, data),
            UploadPlaneLocked(band * 3 + 2, planes[2], format, data),
            rect,
            new Vector4(0f, 0f, 1f, (float)visibleHeight / image.Height),
            VideoConstants(
                SampleMode.Planar,
                image,
                wide ? 65535.0f / ((1 << planarDepth) - 1) : 1.0f,
                planarDepth,
                visibleHeight,
                planes[0].Width,
                planes[0].Height,
                planes[0].Width > planes[1].Width ? 2 : 1,
                planes[0].Height > planes[1].Height ? 2 : 1,
                output)));
        return true;
    }

    private static HardwareLayout? LayoutOf(Format format) => format switch
    {
        Format.NV12 => new HardwareLayout(SampleMode.SemiPlanar, Format.R8_UNorm, Format.R8G8_UNorm, 8, false),
        Format.P010 => new HardwareLayout(SampleMode.SemiPlanar, Format.R16_UNorm, Format.R16G16_UNorm, 10, true),
        Format.P016 => new HardwareLayout(SampleMode.SemiPlanar, Format.R16_UNorm, Format.R16G16_UNorm, 0, true),
        Format.AYUV => new HardwareLayout(SampleMode.Ayuv, Format.R8G8B8A8_UNorm, Format.Unknown, 8, false),
        Format.Y410 => new HardwareLayout(SampleMode.Y410, Format.R10G10B10A2_UNorm, Format.Unknown, 10, false),
        Format.Y416 => new HardwareLayout(SampleMode.Y410, Format.R16G16B16A16_UNorm, Format.Unknown, 0, true),
        _ => null,
    };

    private ID3D11ShaderResourceView TransientViewLocked(ID3D11Texture2D texture, Format format)
    {
        ID3D11ShaderResourceView view = _device.CreateShaderResourceView(texture, new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2D, format, 0, 1));
        _transientViews.Add(view);
        return view;
    }

    private ID3D11ShaderResourceView UploadPlaneLocked(int slot, VideoImage.PlaneLayout plane, Format format, nint data)
    {
        while (_softwarePlanes.Count <= slot)
        {
            _softwarePlanes.Add(new PlaneTexture());
        }
        PlaneTexture texture = _softwarePlanes[slot];
        texture.Ensure(_device, plane.Width, plane.Height, format);
        _context1.UpdateSubresource1(texture.Texture!, 0, new Box(0, 0, 0, plane.Width, plane.Height, 1), data + plane.Offset, (uint)plane.Stride, 0, CopyFlags.None);
        return texture.View!;
    }

    private ID3D11ShaderResourceView UploadFramebufferLocked(Framebuffer framebuffer)
    {
        if (_framebufferTexture.Ensure(_device, framebuffer.Width, framebuffer.Height, Format.B8G8R8A8_UNorm))
        {
            _framebufferVersion = null;
        }
        PixelRegion region = (FramebufferVersion.ChangedBetween(_framebufferVersion, framebuffer.Version) ?? framebuffer.Bounds).Intersect(framebuffer.Bounds);
        if (!region.IsEmpty)
        {
            _context1.UpdateSubresource1(
                _framebufferTexture.Texture!,
                0,
                new Box(region.Left, region.Top, 0, region.Right, region.Bottom, 1),
                framebuffer.BaseAddress + (nint)((long)region.Top * framebuffer.BytesPerRow + (long)region.Left * 4),
                (uint)framebuffer.BytesPerRow,
                0,
                CopyFlags.None);
        }
        _framebufferVersion = framebuffer.Version;
        return _framebufferTexture.View!;
    }

    private unsafe ID3D11ShaderResourceView CursorViewLocked(PixelBitmap bitmap, bool mipmapped)
    {
        for (int i = 0; i < _cursorTextures.Count; i++)
        {
            CursorTexture cached = _cursorTextures[i];
            if (ReferenceEquals(cached.Bitmap, bitmap) && (!mipmapped || cached.Mipmapped))
            {
                _cursorTextures.RemoveAt(i);
                _cursorTextures.Add(cached);
                return cached.View;
            }
        }

        bool singleChannel = bitmap.BytesPerPixel == 1;
        bool usesMips = mipmapped && !singleChannel && bitmap.Width > 1 && bitmap.Height > 1;
        Format format = singleChannel ? Format.R8_UNorm : Format.B8G8R8A8_UNorm;
        ID3D11Texture2D texture = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)bitmap.Width,
            Height = (uint)bitmap.Height,
            MipLevels = usesMips ? 0u : 1u,
            ArraySize = 1,
            Format = format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = usesMips ? BindFlags.ShaderResource | BindFlags.RenderTarget : BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = usesMips ? ResourceOptionFlags.GenerateMips : ResourceOptionFlags.None,
        });
        ID3D11ShaderResourceView view = _device.CreateShaderResourceView(
            texture,
            new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2D, format, 0, unchecked((uint)-1)));
        fixed (byte* pixels = bitmap.Pixels)
        {
            _context1.UpdateSubresource1(texture, 0, new Box(0, 0, 0, bitmap.Width, bitmap.Height, 1), (nint)pixels, (uint)bitmap.BytesPerRow, 0, CopyFlags.None);
        }
        if (usesMips)
        {
            _context.GenerateMips(view);
        }

        if (_cursorTextures.Count >= MaxCachedCursorTextures)
        {
            _cursorTextures[0].Dispose();
            _cursorTextures.RemoveAt(0);
        }
        _cursorTextures.Add(new CursorTexture(bitmap, texture, view, usesMips));
        return view;
    }

    private void BeginPassLocked(ID3D11RenderTargetView target, int width, int height)
    {
        _context.OMSetRenderTargets(target);
        _context.RSSetViewport(0, 0, width, height);
        _context.RSSetState(_rasterizerState);
        _context.ClearRenderTargetView(target, new Color4(0f, 0f, 0f, 1f));
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        _context.IASetInputLayout(null);
        _context.VSSetShader(_quadVs);
        _context.VSSetConstantBuffer(0, _quadConstantBuffer);
    }

    private void EndPassLocked()
    {
        _context.PSSetShaderResources(0, 3, NoShaderResources);
        _context.UnsetRenderTargets();
        foreach (ID3D11ShaderResourceView view in _transientViews)
        {
            view.Dispose();
        }
        _transientViews.Clear();
        _images.Clear();
    }

    private void DrawImagesLocked(ID3D11SamplerState sampler, Size viewSize)
    {
        _context.OMSetBlendState(_opaqueBlendState);
        _context.PSSetShader(_picturePs);
        _context.PSSetConstantBuffer(0, _pictureConstantBuffer);
        _context.PSSetSampler(0, sampler);
        foreach (ref readonly PreparedImage image in CollectionsMarshal.AsSpan(_images))
        {
            SetQuadLocked(image.Rect, image.TextureRect, viewSize);
            PictureConstants constants = image.Constants;
            _context.UpdateSubresource(in constants, _pictureConstantBuffer);
            _context.PSSetShaderResource(0, image.Plane0);
            if (image.Plane1 != null)
            {
                _context.PSSetShaderResource(1, image.Plane1);
            }
            if (image.Plane2 != null)
            {
                _context.PSSetShaderResource(2, image.Plane2);
            }
            _context.Draw(4, 0);
        }
    }

    private void DrawCursorLocked(Rect rect, ID3D11ShaderResourceView view, ID3D11ShaderResourceView? inversion, ID3D11SamplerState sampler, Size viewSize, OutputSpace output)
    {
        SetQuadLocked(rect, new Vector4(0f, 0f, 1f, 1f), viewSize);
        var constants = new CursorConstants
        {
            OutputLinear = output.Linear ? 1 : 0,
            OutputScale = output.Scale,
        };
        _context.UpdateSubresource(in constants, _cursorConstantBuffer);
        _context.PSSetConstantBuffer(0, _cursorConstantBuffer);
        _context.PSSetSampler(0, sampler);
        _context.PSSetShaderResource(0, view);
        _context.OMSetBlendState(_premultipliedBlendState);
        if (inversion != null && !output.Linear)
        {
            _context.PSSetShaderResource(1, inversion);
            _context.PSSetShader(_maskedCursorPs);
            _context.Draw(4, 0);
            _context.OMSetBlendState(_xorInversionBlendState);
            _context.PSSetShader(_cursorInversionPs);
            _context.Draw(4, 0);
        }
        else
        {
            _context.PSSetShader(_cursorPs);
            _context.Draw(4, 0);
        }
    }

    private void SetQuadLocked(Rect rect, Vector4 textureRect, Size viewSize)
    {
        var quad = new QuadConstants
        {
            Rect = new Vector4(
                (float)(rect.Left / viewSize.Width * 2.0 - 1.0),
                (float)(1.0 - rect.Top / viewSize.Height * 2.0),
                (float)(rect.Right / viewSize.Width * 2.0 - 1.0),
                (float)(1.0 - rect.Bottom / viewSize.Height * 2.0)),
            TextureRect = textureRect,
        };
        _context.UpdateSubresource(in quad, _quadConstantBuffer);
    }

    private bool EnsureSwapChainLocked(SwapChainPanel panel, int width, int height, float scaleX, float scaleY, bool wantsHdr)
    {
        if (!wantsHdr)
        {
            _hdrUnavailable = false;
        }
        bool hdr = wantsHdr && !_hdrUnavailable;
        if (_swapChain != null && IsHdr != hdr)
        {
            DestroySwapChainLocked();
        }

        if (_swapChain == null)
        {
            if (!CreateSwapChainLocked(panel, width, height, hdr))
            {
                if (!hdr)
                {
                    return false;
                }
                _hdrUnavailable = true;
                if (!CreateSwapChainLocked(panel, width, height, hdr: false))
                {
                    return false;
                }
            }
        }
        else if (_swapChainWidth != width || _swapChainHeight != height)
        {
            _backBufferView?.Dispose();
            _backBufferView = null;
            _backBuffer?.Dispose();
            _backBuffer = null;
            try
            {
                _swapChain.ResizeBuffers(2, (uint)width, (uint)height, _swapChainFormat, SwapChainFlags.FrameLatencyWaitableObject).CheckError();
                _swapChainWidth = width;
                _swapChainHeight = height;
                _backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
                _backBufferView = _device.CreateRenderTargetView(_backBuffer);
            }
            catch
            {
                DestroySwapChainLocked();
                return false;
            }
        }

        if (MathF.Abs(_swapChainScaleX - scaleX) > 0.0001f || MathF.Abs(_swapChainScaleY - scaleY) > 0.0001f)
        {
            _swapChain!.MatrixTransform = new Matrix3x2(1.0f / scaleX, 0f, 0f, 1.0f / scaleY, 0f, 0f);
            _swapChainScaleX = scaleX;
            _swapChainScaleY = scaleY;
        }
        return true;
    }

    private bool CreateSwapChainLocked(SwapChainPanel panel, int width, int height, bool hdr)
    {
        Format format = hdr ? Format.R16G16B16A16_Float : Format.B8G8R8A8_UNorm;
        IDXGISwapChain2? swapChain = null;
        ID3D11Texture2D? backBuffer = null;
        ID3D11RenderTargetView? backBufferView = null;
        try
        {
            using IDXGIDevice dxgiDevice = _device.QueryInterface<IDXGIDevice>();
            using IDXGIAdapter adapter = dxgiDevice.GetAdapter();
            using IDXGIFactory2 factory = adapter.GetParent<IDXGIFactory2>();
            using IDXGISwapChain1 swapChain1 = factory.CreateSwapChainForComposition(_device, new SwapChainDescription1
            {
                Width = (uint)width,
                Height = (uint)height,
                Format = format,
                Stereo = false,
                SampleDescription = new SampleDescription(1, 0),
                BufferUsage = Usage.RenderTargetOutput,
                BufferCount = 2,
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipSequential,
                AlphaMode = AlphaMode.Ignore,
                Flags = SwapChainFlags.FrameLatencyWaitableObject,
            });
            swapChain = swapChain1.QueryInterface<IDXGISwapChain2>();
            if (hdr)
            {
                using IDXGISwapChain3 swapChain3 = swapChain.QueryInterface<IDXGISwapChain3>();
                if ((swapChain3.CheckColorSpaceSupport(ColorSpaceType.RgbFullG10NoneP709) & SwapChainColorSpaceSupportFlags.Present) == 0)
                {
                    swapChain.Dispose();
                    return false;
                }
                swapChain3.SetColorSpace1(ColorSpaceType.RgbFullG10NoneP709);
            }
            backBuffer = swapChain.GetBuffer<ID3D11Texture2D>(0);
            backBufferView = _device.CreateRenderTargetView(backBuffer);
            if (!BindSwapChain(panel, swapChain.NativePointer))
            {
                backBufferView.Dispose();
                backBuffer.Dispose();
                swapChain.Dispose();
                return false;
            }
            try
            {
                swapChain.MaximumFrameLatency = 1;
            }
            catch (SharpGenException)
            {
            }
            _frameLatencyWaitable = swapChain.FrameLatencyWaitableObject;
            _frameLatencyAcquired = false;
            _swapChain = swapChain;
            _backBuffer = backBuffer;
            _backBufferView = backBufferView;
            _swapChainWidth = width;
            _swapChainHeight = height;
            _swapChainFormat = format;
            _swapChainScaleX = 0;
            _swapChainScaleY = 0;
            return true;
        }
        catch
        {
            backBufferView?.Dispose();
            backBuffer?.Dispose();
            swapChain?.Dispose();
            return false;
        }
    }

    private void DestroySwapChainLocked()
    {
        if (_swapChain != null && _panel != null)
        {
            BindSwapChain(_panel, 0);
        }
        _backBufferView?.Dispose();
        _backBufferView = null;
        _backBuffer?.Dispose();
        _backBuffer = null;
        _swapChain?.Dispose();
        _swapChain = null;
        if (_frameLatencyWaitable != 0)
        {
            Win32.CloseHandle(_frameLatencyWaitable);
            _frameLatencyWaitable = 0;
        }
        _frameLatencyAcquired = false;
        _pendingPresentations.Clear();
        _swapChainWidth = 0;
        _swapChainHeight = 0;
        _swapChainFormat = Format.Unknown;
    }

    private static bool BindSwapChain(SwapChainPanel panel, nint swapChain)
    {
        nint unknown = ((IWinRTObject)panel).NativeObject.ThisPtr;
        if (unknown == 0)
        {
            return false;
        }
        ISwapChainPanelNative? panelNative = null;
        try
        {
            panelNative = (ISwapChainPanelNative)Win32.ComWrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.UniqueInstance);
            return panelNative.SetSwapChain(swapChain) >= 0;
        }
        catch (InvalidCastException)
        {
            return false;
        }
        finally
        {
            Win32.FinalRelease(panelNative);
        }
    }

    private static PictureConstants BaseConstants(
        SampleMode mode,
        VideoTransfer transfer,
        VideoPrimaries primaries,
        OutputSpace output,
        int visibleWidth,
        int visibleHeight,
        int textureWidth,
        int textureHeight)
    {
        Matrix4x4 toSrgb = primaries switch
        {
            VideoPrimaries.DisplayP3 => DisplayP3ToSrgb,
            VideoPrimaries.Bt2020 => Bt2020ToSrgb,
            _ => Matrix4x4.Identity,
        };
        Vector2 uvMax = UvMax(visibleWidth, visibleHeight, textureWidth, textureHeight);
        return new PictureConstants
        {
            SampleMode = (int)mode,
            InputTransfer = transfer switch
            {
                VideoTransfer.Pq => 1,
                VideoTransfer.Hlg => 2,
                _ => 0,
            },
            OutputLinear = output.Linear ? 1 : 0,
            ConvertsColor = output.Linear || transfer != VideoTransfer.Srgb || primaries != VideoPrimaries.Srgb ? 1 : 0,
            SampleScale = 1.0f,
            YScale = 1.0f,
            UvScale = 1.0f,
            OutputScale = output.Scale,
            LumaUvMax = uvMax,
            ChromaUvMax = uvMax,
            PrimariesRow0 = new Vector4(toSrgb.M11, toSrgb.M12, toSrgb.M13, 0f),
            PrimariesRow1 = new Vector4(toSrgb.M21, toSrgb.M22, toSrgb.M23, 0f),
            PrimariesRow2 = new Vector4(toSrgb.M31, toSrgb.M32, toSrgb.M33, 0f),
        };
    }

    private static PictureConstants VideoConstants(
        SampleMode mode,
        VideoImage image,
        float sampleScale,
        int depth,
        int visibleHeight,
        int textureWidth,
        int textureHeight,
        int chromaDivisionX,
        int chromaDivisionY,
        OutputSpace output)
    {
        PictureConstants constants = BaseConstants(mode, image.Transfer, image.Primaries, output, image.Width, visibleHeight, textureWidth, textureHeight);
        constants.SampleScale = sampleScale;
        constants.ChromaUvMax = UvMax(
            (image.Width + chromaDivisionX - 1) / chromaDivisionX,
            (visibleHeight + chromaDivisionY - 1) / chromaDivisionY,
            (textureWidth + chromaDivisionX - 1) / chromaDivisionX,
            (textureHeight + chromaDivisionY - 1) / chromaDivisionY);

        float maxCode = (1 << depth) - 1;
        int step = 1 << (depth - 8);
        if (image.IsFullRange)
        {
            constants.UvOffset = -(1 << (depth - 1)) / maxCode;
        }
        else
        {
            constants.YScale = maxCode / (219.0f * step);
            constants.YOffset = -16.0f / 219.0f;
            constants.UvScale = maxCode / (224.0f * step);
            constants.UvOffset = -128.0f / 224.0f;
        }

        if (image.ColorMatrix == NativeAv.ColorMatrixRgb)
        {
            if (image.IsFullRange)
            {
                constants.UvOffset = 0.0f;
            }
            else
            {
                constants.UvScale = constants.YScale;
                constants.UvOffset = constants.YOffset;
            }
            constants.YuvRow0 = new Vector4(0f, 0f, 1f, 0f);
            constants.YuvRow1 = new Vector4(1f, 0f, 0f, 0f);
            constants.YuvRow2 = new Vector4(0f, 1f, 0f, 0f);
            return constants;
        }

        var (kr, kb) = image.ColorMatrix switch
        {
            NativeAv.ColorMatrixBt709 => (0.2126f, 0.0722f),
            NativeAv.ColorMatrixBt2020Ncl or NativeAv.ColorMatrixBt2020Cl => (0.2627f, 0.0593f),
            NativeAv.ColorMatrixBt470Bg or NativeAv.ColorMatrixSmpte170M => (0.299f, 0.114f),
            NativeAv.ColorMatrixFcc => (0.30f, 0.11f),
            NativeAv.ColorMatrixSmpte240M => (0.212f, 0.087f),
            _ => image.Transfer != VideoTransfer.Srgb || image.Primaries == VideoPrimaries.Bt2020 ? (0.2627f, 0.0593f) : (0.2126f, 0.0722f),
        };
        float kg = 1.0f - kr - kb;
        constants.YuvRow0 = new Vector4(1f, 0f, 2.0f * (1.0f - kr), 0f);
        constants.YuvRow1 = new Vector4(1f, -2.0f * kb * (1.0f - kb) / kg, -2.0f * kr * (1.0f - kr) / kg, 0f);
        constants.YuvRow2 = new Vector4(1f, 2.0f * (1.0f - kb), 0f, 0f);
        return constants;
    }

    private static Vector2 UvMax(int visibleWidth, int visibleHeight, int textureWidth, int textureHeight) =>
        new(
            Math.Max(0.5f, visibleWidth - 0.5f) / Math.Max(1, textureWidth),
            Math.Max(0.5f, visibleHeight - 0.5f) / Math.Max(1, textureHeight));

    private static Matrix4x4 Primaries(float m11, float m12, float m13, float m21, float m22, float m23, float m31, float m32, float m33) =>
        new(m11, m12, m13, 0f, m21, m22, m23, 0f, m31, m32, m33, 0f, 0f, 0f, 0f, 1f);

    private static Matrix4x4 Invert(Matrix4x4 matrix) =>
        Matrix4x4.Invert(matrix, out Matrix4x4 inverted) ? inverted : throw new InvalidOperationException("invert the primaries matrix");

    private ID3D11SamplerState SelectSampler(float pixelsPerTexel) =>
        pixelsPerTexel >= 2.0f || MathF.Abs(pixelsPerTexel - 1.0f) < 0.001f ? _nearestSampler : _linearSampler;

    private static Texture2DDescription Describe(int width, int height, Format format, BindFlags bindFlags, ResourceUsage usage, CpuAccessFlags cpuAccess) => new()
    {
        Width = (uint)width,
        Height = (uint)height,
        MipLevels = 1,
        ArraySize = 1,
        Format = format,
        SampleDescription = new SampleDescription(1, 0),
        Usage = usage,
        BindFlags = bindFlags,
        CPUAccessFlags = cpuAccess,
        MiscFlags = ResourceOptionFlags.None,
    };

    private static unsafe byte[] CompileShader(string entryPoint, string target)
    {
        ReadOnlySpan<byte> source = HlslSource;
        int hr;
        nint code;
        nint errors;
        fixed (byte* sourceData = source)
        {
            hr = Win32.D3DCompile(sourceData, (nuint)source.Length, "ScreenRenderer.hlsl", 0, 0, entryPoint, target, D3DCompileOptimizationLevel3, 0, out code, out errors);
        }
        using Blob? codeBlob = code != 0 ? new Blob(code) : null;
        using Blob? errorBlob = errors != 0 ? new Blob(errors) : null;
        if (hr < 0 || codeBlob == null)
        {
            throw new InvalidOperationException($"compile shader {entryPoint}: {errorBlob?.AsString() ?? $"0x{hr:X8}"}");
        }
        return codeBlob.AsBytes();
    }

    private static SamplerDescription Sampler(Filter filter, float maxLod) =>
        new(filter, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp, 0.0f, 1, ComparisonFunction.Never, 0.0f, maxLod);

    private ID3D11BlendState CreateBlendState(bool enable, Blend source, Blend destination, Blend sourceAlpha, Blend destinationAlpha)
    {
        var description = new BlendDescription
        {
            AlphaToCoverageEnable = false,
            IndependentBlendEnable = false,
        };
        description.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = enable,
            SourceBlend = source,
            DestinationBlend = destination,
            BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = sourceAlpha,
            DestinationBlendAlpha = destinationAlpha,
            BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All,
        };
        return _device.CreateBlendState(description);
    }

    [MemberNotNull(
        nameof(_device), nameof(_context), nameof(_context1),
        nameof(_quadVs), nameof(_picturePs), nameof(_cursorPs), nameof(_maskedCursorPs), nameof(_cursorInversionPs),
        nameof(_quadConstantBuffer), nameof(_pictureConstantBuffer), nameof(_cursorConstantBuffer),
        nameof(_linearSampler), nameof(_nearestSampler), nameof(_mipmappedSampler),
        nameof(_opaqueBlendState), nameof(_premultipliedBlendState), nameof(_xorInversionBlendState),
        nameof(_rasterizerState))]
    private void CreateDeviceResourcesLocked()
    {
        ShaderBytecode shaders = Shaders.Value;
        _device = CreateDevice();
        _context = _device.ImmediateContext;
        _context1 = _context.QueryInterface<ID3D11DeviceContext1>();
        _multithread = _device.QueryInterfaceOrNull<ID3D11Multithread>();
        _multithread?.SetMultithreadProtected(true);

        _quadVs = _device.CreateVertexShader(shaders.Quad);
        _picturePs = _device.CreatePixelShader(shaders.Picture);
        _cursorPs = _device.CreatePixelShader(shaders.Cursor);
        _maskedCursorPs = _device.CreatePixelShader(shaders.MaskedCursor);
        _cursorInversionPs = _device.CreatePixelShader(shaders.CursorInversion);

        _quadConstantBuffer = _device.CreateBuffer((uint)Unsafe.SizeOf<QuadConstants>(), BindFlags.ConstantBuffer, ResourceUsage.Default);
        _pictureConstantBuffer = _device.CreateBuffer((uint)Unsafe.SizeOf<PictureConstants>(), BindFlags.ConstantBuffer, ResourceUsage.Default);
        _cursorConstantBuffer = _device.CreateBuffer((uint)Unsafe.SizeOf<CursorConstants>(), BindFlags.ConstantBuffer, ResourceUsage.Default);

        _linearSampler = _device.CreateSamplerState(Sampler(Filter.MinMagLinearMipPoint, 0.0f));
        _nearestSampler = _device.CreateSamplerState(Sampler(Filter.MinLinearMagMipPoint, 0.0f));
        _mipmappedSampler = _device.CreateSamplerState(Sampler(Filter.MinMagMipLinear, float.MaxValue));

        _opaqueBlendState = CreateBlendState(false, Blend.One, Blend.Zero, Blend.One, Blend.Zero);
        _premultipliedBlendState = CreateBlendState(true, Blend.One, Blend.InverseSourceAlpha, Blend.One, Blend.InverseSourceAlpha);
        _xorInversionBlendState = CreateBlendState(true, Blend.InverseDestinationColor, Blend.InverseSourceColor, Blend.Zero, Blend.One);

        _rasterizerState = _device.CreateRasterizerState(RasterizerDescription.CullNone);
    }

    private void ReleaseDeviceResourcesLocked()
    {
        DestroySwapChainLocked();
        _framebufferTexture.Dispose();
        _framebufferVersion = null;
        foreach (PlaneTexture plane in _softwarePlanes)
        {
            plane.Dispose();
        }
        _softwarePlanes.Clear();
        foreach (CursorTexture cursor in _cursorTextures)
        {
            cursor.Dispose();
        }
        _cursorTextures.Clear();

        DisposeAndClear(ref _rasterizerState);
        DisposeAndClear(ref _opaqueBlendState);
        DisposeAndClear(ref _premultipliedBlendState);
        DisposeAndClear(ref _xorInversionBlendState);
        DisposeAndClear(ref _linearSampler);
        DisposeAndClear(ref _nearestSampler);
        DisposeAndClear(ref _mipmappedSampler);
        DisposeAndClear(ref _quadConstantBuffer);
        DisposeAndClear(ref _pictureConstantBuffer);
        DisposeAndClear(ref _cursorConstantBuffer);
        DisposeAndClear(ref _quadVs);
        DisposeAndClear(ref _picturePs);
        DisposeAndClear(ref _cursorPs);
        DisposeAndClear(ref _maskedCursorPs);
        DisposeAndClear(ref _cursorInversionPs);
        DisposeAndClear(ref _multithread);
        DisposeAndClear(ref _context1);
        DisposeAndClear(ref _context);
        DisposeAndClear(ref _device);
    }

    private static void DisposeAndClear<T>(ref T resource) where T : class?, IDisposable?
    {
        resource?.Dispose();
        resource = null!;
    }

    private static readonly FeatureLevel[] FeatureLevels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];

    internal static ID3D11Device? CreateVideoDevice() =>
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, FeatureLevels, out ID3D11Device? device).Success
            ? device
            : null;

    private static ID3D11Device CreateDevice()
    {
        if (CreateVideoDevice() is { } videoDevice)
        {
            return videoDevice;
        }
        if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, FeatureLevels, out ID3D11Device? hardwareDevice).Success && hardwareDevice != null)
        {
            return hardwareDevice;
        }
        D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, FeatureLevels, out ID3D11Device? warpDevice).CheckError();
        return warpDevice!;
    }
}
