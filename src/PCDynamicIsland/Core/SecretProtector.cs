using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PCDynamicIsland.Core;

/// <summary>
/// Protects small secrets (the VLC web-interface password) in settings.json. On Windows the value is encrypted with DPAPI
/// for the current user ("dpapi:" + base64) so it cannot be read by copying settings.json to another PC or account.
/// On other platforms (unit tests on Linux) it falls back to plain base64 ("b64:" - obfuscation only).
/// A value without a known prefix is treated as legacy plain text.
/// </summary>
public static class SecretProtector
{
    private const string Dpapi = "dpapi:";
    private const string Base64 = "b64:";

    public static string Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var data = Encoding.UTF8.GetBytes(plain);
        if (OperatingSystem.IsWindows())
        {
            var enc = DpapiCall(data, protect: true);
            if (enc != null) return Dpapi + Convert.ToBase64String(enc);
        }
        return Base64 + Convert.ToBase64String(data);
    }

    public static string Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try
        {
            if (stored.StartsWith(Dpapi, StringComparison.Ordinal))
            {
                if (!OperatingSystem.IsWindows()) return "";
                var dec = DpapiCall(Convert.FromBase64String(stored.Substring(Dpapi.Length)), protect: false);
                return dec == null ? "" : Encoding.UTF8.GetString(dec);
            }
            if (stored.StartsWith(Base64, StringComparison.Ordinal))
                return Encoding.UTF8.GetString(Convert.FromBase64String(stored.Substring(Base64.Length)));
        }
        catch (Exception ex) { Logger.Error("Could not decode stored secret", ex); return ""; }
        return stored;   // legacy plain text
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string? szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr h);

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    private static byte[]? DpapiCall(byte[] input, bool protect)
    {
        var inBlob = new DATA_BLOB { cbData = input.Length, pbData = Marshal.AllocHGlobal(Math.Max(1, input.Length)) };
        try
        {
            Marshal.Copy(input, 0, inBlob.pbData, input.Length);
            DATA_BLOB outBlob;
            bool ok = protect
                ? CryptProtectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob);
            if (!ok) return null;
            try
            {
                var result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally { if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData); }
        }
        catch (Exception ex) { Logger.Error("DPAPI call failed", ex); return null; }
        finally { Marshal.FreeHGlobal(inBlob.pbData); }
    }
}
