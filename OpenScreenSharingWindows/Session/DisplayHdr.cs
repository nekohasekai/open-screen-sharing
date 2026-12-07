using Vortice.DXGI;

namespace Io.Nekohasekai.ScreenSharing.Session;

public static class DisplayHdr
{
    public static bool IsSupported(nint monitor)
    {
        using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint adapterIndex = 0; factory.EnumAdapters1(adapterIndex, out IDXGIAdapter1? adapter).Success; adapterIndex++)
        {
            using (adapter)
            {
                for (uint outputIndex = 0; adapter!.EnumOutputs(outputIndex, out IDXGIOutput? output).Success; outputIndex++)
                {
                    using (output)
                    {
                        using IDXGIOutput6? output6 = output!.QueryInterfaceOrNull<IDXGIOutput6>();
                        if (output6 == null)
                        {
                            continue;
                        }
                        OutputDescription1 description = output6.Description1;
                        if (description.AttachedToDesktop
                            && description.Monitor == monitor
                            && description.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020)
                        {
                            return true;
                        }
                    }
                }
            }
        }
        return false;
    }
}
