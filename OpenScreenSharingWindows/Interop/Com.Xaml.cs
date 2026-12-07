using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Io.Nekohasekai.ScreenSharing.Interop;

[GeneratedComInterface]
[Guid("63aad0b8-7c24-40ff-85a8-640d944cc325")]
internal partial interface ISwapChainPanelNative
{
    [PreserveSig]
    int SetSwapChain(nint swapChain);
}
