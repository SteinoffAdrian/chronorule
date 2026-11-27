using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ChronoRule.Core.Services;

/// <summary>
/// Protects local sensitive strings (such as optional user-provided API keys) using Windows DPAPI
/// (CryptProtectData / CryptUnprotectData, CurrentUser scope) without requiring external NuGet packages.
/// </summary>
public static class DpapiSecretProtector
{
    private const string DpapiPrefix = "dpapi:";
    private const string FallbackPrefix = "local:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ChronoRule.Secret.v4");

    public static string Protect(string? plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext))
        {
            return string.Empty;
        }

        var raw = Encoding.UTF8.GetBytes(plaintext.Trim());

        if (OperatingSystem.IsWindows())
        {
            if (TryDpapiProtect(raw, out var protectedBytes))
            {
                return DpapiPrefix + Convert.ToBase64String(protectedBytes);
            }
        }

        // Cross-platform deterministic obfuscation fallback for non-Windows test hosts
        var key = SHA256.HashData(Entropy);
        var buf = new byte[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            buf[i] = (byte)(raw[i] ^ key[i % key.Length]);
        }
        return FallbackPrefix + Convert.ToBase64String(buf);
    }

    public static string Unprotect(string? storedValue)
    {
        if (string.IsNullOrWhiteSpace(storedValue))
        {
            return string.Empty;
        }

        var trimmed = storedValue.Trim();
        if (trimmed.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            if (!OperatingSystem.IsWindows())
            {
                return string.Empty;
            }

            try
            {
                var cipher = Convert.FromBase64String(trimmed[DpapiPrefix.Length..]);
                return TryDpapiUnprotect(cipher, out var plainBytes)
                    ? Encoding.UTF8.GetString(plainBytes)
                    : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        if (trimmed.StartsWith(FallbackPrefix, StringComparison.Ordinal))
        {
            try
            {
                var buf = Convert.FromBase64String(trimmed[FallbackPrefix.Length..]);
                var key = SHA256.HashData(Entropy);
                var raw = new byte[buf.Length];
                for (int i = 0; i < buf.Length; i++)
                {
                    raw[i] = (byte)(buf[i] ^ key[i % key.Length]);
                }
                return Encoding.UTF8.GetString(raw);
            }
            catch
            {
                return string.Empty;
            }
        }

        return string.Empty;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DataBlob
    {
        public int cbData;
        public nint pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        nint ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint LocalFree(nint hMem);

    private static bool TryDpapiProtect(byte[] plainBytes, out byte[] protectedBytes)
    {
        protectedBytes = Array.Empty<byte>();
        var inHandle = GCHandle.Alloc(plainBytes, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        DataBlob outBlob = default;
        try
        {
            var inBlob = new DataBlob { cbData = plainBytes.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DataBlob { cbData = Entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            const int CryptProtectUiForbidden = 0x1;

            if (!CryptProtectData(ref inBlob, null, ref entBlob, nint.Zero, nint.Zero, CryptProtectUiForbidden, out outBlob))
            {
                return false;
            }

            protectedBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, protectedBytes, 0, outBlob.cbData);
            return true;
        }
        finally
        {
            if (outBlob.pbData != nint.Zero) LocalFree(outBlob.pbData);
            inHandle.Free();
            entHandle.Free();
        }
    }

    private static bool TryDpapiUnprotect(byte[] cipherBytes, out byte[] plainBytes)
    {
        plainBytes = Array.Empty<byte>();
        var inHandle = GCHandle.Alloc(cipherBytes, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        DataBlob outBlob = default;
        try
        {
            var inBlob = new DataBlob { cbData = cipherBytes.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DataBlob { cbData = Entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            const int CryptProtectUiForbidden = 0x1;

            if (!CryptUnprotectData(ref inBlob, nint.Zero, ref entBlob, nint.Zero, nint.Zero, CryptProtectUiForbidden, out outBlob))
            {
                return false;
            }

            plainBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);
            return true;
        }
        finally
        {
            if (outBlob.pbData != nint.Zero) LocalFree(outBlob.pbData);
            inHandle.Free();
            entHandle.Free();
        }
    }
}
