using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Io.Nekohasekai.ScreenSharing.Interop;

internal static unsafe partial class Win32
{
    public const int SOk = 0;
    public const int ENotImpl = unchecked((int)0x80004001);
    public const int EFail = unchecked((int)0x80004005);
    public const int ErrorCancelled = unchecked((int)0x800704C7);

    public const uint ClsctxInprocServer = 0x1;
    public const uint ClsctxAll = 0x17;
    public const uint CoinitMultithreaded = 0x0;

    public const uint Infinite = 0xFFFFFFFF;
    public const uint WaitObject0 = 0x00000000;

    public const int SwRestore = 9;
    public const uint MbOk = 0;
    public const uint MonitorDefaultToNearest = 2;
    public const uint ImageCursor = 2;
    public const uint LrShared = 0x00008000;
    public const uint DiNormal = 3;
    public const uint MapvkVkToChar = 2;
    public const int VkCapital = 0x14;
    public const nint IdcArrow = 32512;
    public const nint IdcIBeam = 32513;
    public const nint IdcCross = 32515;
    public const nint IdcSizeNwse = 32642;
    public const nint IdcSizeNesw = 32643;
    public const nint IdcSizeWe = 32644;
    public const nint IdcSizeNs = 32645;
    public const nint IdcSizeAll = 32646;
    public const nint IdcNo = 32648;
    public const nint IdcHand = 32649;

    public const uint WmGetMinMaxInfo = 0x0024;

    public static readonly StrategyBasedComWrappers ComWrappers = new();

    private static readonly Guid IidIUnknown = new("00000000-0000-0000-c000-000000000046");

    public static T CreateComObject<T>(in Guid clsid) where T : class
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(clsid, 0, ClsctxInprocServer, IidIUnknown, out var instance));
        return WrapComObject<T>(instance);
    }

    public static T WrapComObject<T>(nint ownedInstance) where T : class
    {
        try
        {
            return (T)ComWrappers.GetOrCreateObjectForComInstance(ownedInstance, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(ownedInstance);
        }
    }

    public static void FinalRelease(object? comObject) => (comObject as ComObject)?.FinalRelease();
}
