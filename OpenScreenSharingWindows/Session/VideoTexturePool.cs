using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Box = Vortice.Mathematics.Box;

namespace Io.Nekohasekai.ScreenSharing.Session;

internal sealed class VideoTexturePool : IDisposable
{
    private const int MaxSpares = 8;

    private readonly record struct Spare(ID3D11Texture2D Texture, int Width, int Height, Format Format);

    private readonly Lock _lock = new();
    private readonly List<Spare> _spares = [];
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private bool _disposed;

    public VideoTexturePool(ID3D11Device device)
    {
        _device = device;
        _context = device.ImmediateContext;
    }

    public nint DevicePointer => _device.NativePointer;

    public bool IsDeviceLost => _device.DeviceRemovedReason.Failure;

    public VideoImage CopyHardwareFrame(in SsavVideoFrame raw, VideoTransfer transfer, VideoPrimaries primaries)
    {
        Format format = (Format)raw.DxgiFormat;
        int width = raw.TextureWidth;
        int height = raw.TextureHeight;
        ID3D11Texture2D? destination = null;
        lock (_lock)
        {
            int index = _spares.FindIndex(spare => spare.Width == width && spare.Height == height && spare.Format == format);
            if (index >= 0)
            {
                destination = _spares[index].Texture;
                _spares.RemoveAt(index);
            }
        }
        destination ??= _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
        });

        Marshal.AddRef(raw.D3D11Texture);
        using var source = new ID3D11Texture2D(raw.D3D11Texture);
        _context.CopySubresourceRegion(destination, 0, 0, 0, 0, source, raw.D3D11Subresource, new Box(0, 0, 0, width, height, 1));
        return new VideoImage(in raw, transfer, primaries, this, destination, 0, []);
    }

    public void Recycle(ID3D11Texture2D texture, int width, int height, Format format)
    {
        ID3D11Texture2D? evicted = texture;
        lock (_lock)
        {
            if (!_disposed)
            {
                _spares.Add(new Spare(texture, width, height, format));
                evicted = null;
                if (_spares.Count > MaxSpares)
                {
                    evicted = _spares[0].Texture;
                    _spares.RemoveAt(0);
                }
            }
        }
        evicted?.Dispose();
    }

    public void Dispose()
    {
        Spare[] spares;
        lock (_lock)
        {
            _disposed = true;
            spares = [.. _spares];
            _spares.Clear();
        }
        foreach (Spare spare in spares)
        {
            spare.Texture.Dispose();
        }
        _context.Dispose();
        _device.Dispose();
    }
}
