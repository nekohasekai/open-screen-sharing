using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Io.Nekohasekai.ScreenSharing.Interop;

namespace Io.Nekohasekai.ScreenSharing.Model;

internal sealed record UndecryptablePassword(string Username, byte[] Data);

internal static unsafe class CredentialProtection
{
    private const uint CryptProtectUiForbidden = 0x1;

    public static byte[] Protect(string text) =>
        Transform(Encoding.UTF8.GetBytes(text), protect: true);

    public static string Unprotect(byte[] data) =>
        Encoding.UTF8.GetString(Transform(data, protect: false));

    private static byte[] Transform(byte[] data, bool protect)
    {
        byte placeholder = 0;
        fixed (byte* input = data)
        {
            var inputBlob = new DataBlob { Size = (uint)data.Length, Data = data.Length == 0 ? &placeholder : input };
            DataBlob outputBlob;
            var succeeded = protect
                ? Win32.CryptProtectData(&inputBlob, null, null, null, null, CryptProtectUiForbidden, &outputBlob)
                : Win32.CryptUnprotectData(&inputBlob, null, null, null, null, CryptProtectUiForbidden, &outputBlob);
            if (!succeeded)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
            try
            {
                return new ReadOnlySpan<byte>(outputBlob.Data, (int)outputBlob.Size).ToArray();
            }
            finally
            {
                Win32.LocalFree(outputBlob.Data);
            }
        }
    }
}
