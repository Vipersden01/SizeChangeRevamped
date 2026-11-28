using System.Security.Cryptography;

namespace SizeChange.Sync;

public static class SyncCrypto
{
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;

    public static byte[] Sha256(ReadOnlySpan<byte> data) => SHA256.HashData(data);

    /// <summary>AES-256-GCM. Output is ciphertext followed by the 16-byte tag.</summary>
    public static byte[] Seal(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> plain)
    {
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag, aad);

        var result = new byte[cipher.Length + TagSize];
        cipher.CopyTo(result, 0);
        tag.CopyTo(result.AsSpan(cipher.Length));
        return result;
    }

    public static byte[]? Open(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> sealedBody)
    {
        if (sealedBody.Length < TagSize)
            return null;

        var cipherLen = sealedBody.Length - TagSize;
        var plain = new byte[cipherLen];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, sealedBody[..cipherLen], sealedBody[cipherLen..], plain, aad);
            return plain;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
