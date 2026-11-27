using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ChronoRule.Core.Infrastructure;

public static class DataProtectionHelper
{
    public const string DpapiPrefix = "DPAPI:";

    public static bool IsProtectedString(string? value) =>
        !string.IsNullOrEmpty(value) && value.StartsWith(DpapiPrefix, StringComparison.Ordinal);

    public static string ProtectTitle(string plainText)
    {
        if (string.IsNullOrEmpty(plainText) || IsProtectedString(plainText))
        {
            return plainText;
        }

        if (!OperatingSystem.IsWindows())
        {
            return plainText;
        }

        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        if (TryProtectBytesWindows(plainBytes, out var protectedBytes))
        {
            return DpapiPrefix + Convert.ToBase64String(protectedBytes);
        }

        return plainText;
    }

    public static string? UnprotectTitle(string? storedText)
    {
        if (string.IsNullOrEmpty(storedText) || !IsProtectedString(storedText))
        {
            return storedText;
        }

        if (!OperatingSystem.IsWindows())
        {
            return "[Cifrado en Windows]";
        }

        try
        {
            var cipherBytes = Convert.FromBase64String(storedText[DpapiPrefix.Length..]);
            if (TryUnprotectBytesWindows(cipherBytes, out var plainBytes))
            {
                return Encoding.UTF8.GetString(plainBytes);
            }
        }
        catch
        {
        }

        return "[Título cifrado]";
    }

    public static (byte[] Salt, byte[] Nonce, byte[] Tag, byte[] Ciphertext) EncryptAesGcm(byte[] plaintext, string passphrase)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] key = DeriveKey(passphrase, salt);
        byte[] nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[AesGcm.TagByteSizes.MaxSize];

        using var aes = new AesGcm(key, AesGcm.TagByteSizes.MaxSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);
        CryptographicOperations.ZeroMemory(key);

        return (salt, nonce, tag, ciphertext);
    }

    public static byte[] DecryptAesGcm(byte[] salt, byte[] nonce, byte[] tag, byte[] ciphertext, string passphrase)
    {
        byte[] key = DeriveKey(passphrase, salt);
        byte[] plaintext = new byte[ciphertext.Length];

        try
        {
            using var aes = new AesGcm(key, AesGcm.TagByteSizes.MaxSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static string ComputeSha256Hex(byte[] data)
    {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static byte[] DeriveKey(string passphrase, byte[] salt)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(passphrase),
            salt,
            iterations: 100_000,
            HashAlgorithmName.SHA256,
            outputLength: 32);
    }

    private static bool TryProtectBytesWindows(byte[] plainBytes, out byte[] protectedBytes)
    {
        protectedBytes = Array.Empty<byte>();
        nint inputPtr = Marshal.AllocHGlobal(plainBytes.Length);
        try
        {
            Marshal.Copy(plainBytes, 0, inputPtr, plainBytes.Length);
            var inBlob = new NativeMethods.DATA_BLOB
            {
                cbData = plainBytes.Length,
                pbData = inputPtr
            };

            if (!NativeMethods.CryptProtectData(
                ref inBlob,
                "ChronoRuleTitle",
                nint.Zero,
                nint.Zero,
                nint.Zero,
                NativeMethods.CryptProtectUiForbidden,
                out var outBlob))
            {
                return false;
            }

            try
            {
                protectedBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, protectedBytes, 0, outBlob.cbData);
                return true;
            }
            finally
            {
                if (outBlob.pbData != nint.Zero)
                {
                    NativeMethods.LocalFree(outBlob.pbData);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);
        }
    }

    private static bool TryUnprotectBytesWindows(byte[] cipherBytes, out byte[] plainBytes)
    {
        plainBytes = Array.Empty<byte>();
        nint inputPtr = Marshal.AllocHGlobal(cipherBytes.Length);
        try
        {
            Marshal.Copy(cipherBytes, 0, inputPtr, cipherBytes.Length);
            var inBlob = new NativeMethods.DATA_BLOB
            {
                cbData = cipherBytes.Length,
                pbData = inputPtr
            };

            if (!NativeMethods.CryptUnprotectData(
                ref inBlob,
                nint.Zero,
                nint.Zero,
                nint.Zero,
                nint.Zero,
                NativeMethods.CryptProtectUiForbidden,
                out var outBlob))
            {
                return false;
            }

            try
            {
                plainBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);
                return true;
            }
            finally
            {
                if (outBlob.pbData != nint.Zero)
                {
                    NativeMethods.LocalFree(outBlob.pbData);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);
        }
    }
}
