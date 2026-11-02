using System.Security.Cryptography;
using System.Text;

namespace DailyTracker.Api.Security;

// AES-256-GCM for free-text columns. Stored form: "enc:v1:" + base64(nonce | tag | ciphertext).
// Authenticated encryption, so tampering with a stored value fails decryption instead of returning garbage.
public sealed class FieldCipher
{
    private const string Prefix = "enc:v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;

    public FieldCipher(string base64Key)
    {
        _key = Convert.FromBase64String(base64Key);
        if (_key.Length != 32)
            throw new InvalidOperationException("Security:DataKey must be a base64-encoded 32-byte key.");
    }

    public string Encrypt(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return plain ?? "";
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var data = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, data, cipher, tag);

        var packed = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(packed, 0);
        tag.CopyTo(packed, NonceSize);
        cipher.CopyTo(packed, NonceSize + TagSize);
        return Prefix + Convert.ToBase64String(packed);
    }

    public string Decrypt(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return stored ?? "";
        // Values without the prefix are plain text (for example, written before encryption was enabled).
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;

        var packed = Convert.FromBase64String(stored[Prefix.Length..]);
        var nonce = packed[..NonceSize];
        var tag = packed[NonceSize..(NonceSize + TagSize)];
        var cipher = packed[(NonceSize + TagSize)..];
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);
        return Encoding.UTF8.GetString(plain);
    }
}
