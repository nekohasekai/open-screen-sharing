using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.Model;

public static class DeviceModel
{
    private const int ComputerNameDnsHostname = 1;

    private static readonly Lazy<string> CachedName = new(ReadName);

    public static string Name => CachedName.Value;

    private static unsafe string ReadName()
    {
        uint size = 0;
        Win32.GetComputerNameExW(ComputerNameDnsHostname, null, ref size);
        if (size > 1)
        {
            var buffer = stackalloc char[(int)size];
            if (Win32.GetComputerNameExW(ComputerNameDnsHostname, buffer, ref size) && size > 0)
            {
                return new string(buffer, 0, (int)size);
            }
        }
        return Environment.MachineName;
    }
}
