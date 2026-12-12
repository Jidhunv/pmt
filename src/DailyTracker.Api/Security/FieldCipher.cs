using System.Security.Cryptography;
using System.Text;

namespace DailyTracker.Api.Security;

// AES-256-GCM for stored data, with versioned keys so the data key can be rotated.
// Text is stored as "enc:v2:<key id>:" + base64(nonce | tag | ciphertext). The key id says which key wrote the value,
// so after a rotation the old key still reads old values until the re-encrypt step rewrites them under the new key.
// Values written before key ids ("enc:v1:") and whole-file bytes are read with any known key.
// Authenticated encryption, so tampering with a stored value fails decryption instead of returning garbage.
public sealed class FieldCipher
{
    private const string Prefix = "enc:v2:";
    private const string LegacyPrefix = "enc:v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _current;
    private readonly string _currentId;
    private readonly List<byte[]> _keys = []; // current first, then previous keys still able to decrypt

    // base64Key is the current data key. previousBase64Keys are older keys kept only so their values can still be read
    // until they are re-encrypted (DT_DATA_KEY_PREVIOUS in .env, comma separated).
    public FieldCipher(string base64Key, IEnumerable<string>? previousBase64Keys = null)
    {
        _current = ParseKey(base64Key, "DT_DATA_KEY");
        _currentId = KeyId(_current);
        _keys.Add(_current);
        foreach (var previous in previousBase64Keys ?? [])
        {
            if (string.IsNullOrWhiteSpace(previous)) continue;
            var key = ParseKey(previous.Trim(), "DT_DATA_KEY_PREVIOUS");
            if (!_keys.Any(k => k.AsSpan().SequenceEqual(key))) _keys.Add(key);
        }
    }

    // The id of the current key. Stored with each rotation so the app can tell when the key has changed.
    public string CurrentKeyId => _currentId;

    // A short public fingerprint of a key. It identifies the key without revealing it.
    public static string KeyId(byte[] key) => Convert.ToHexString(SHA256.HashData(key))[..8].ToLowerInvariant();

    public static byte[] ParseKey(string base64Key, string name)
    {
        byte[] key;
        try { key = Convert.FromBase64String(base64Key); }
        catch (FormatException) { throw new InvalidOperationException($"{name} must be a base64-encoded 32-byte key."); }
        if (key.Length != 32) throw new InvalidOperationException($"{name} must be a base64-encoded 32-byte key.");
        return key;
    }

    public string Encrypt(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return plain ?? "";
        return $"{Prefix}{_currentId}:" + Convert.ToBase64String(EncryptBytes(Encoding.UTF8.GetBytes(plain)));
    }

    // The same scheme for whole files: nonce | tag | ciphertext, under the current key.
    public byte[] EncryptBytes(byte[] data)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[data.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(_current, TagSize);
        aes.Encrypt(nonce, data, cipher, tag);

        var packed = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(packed, 0);
        tag.CopyTo(packed, NonceSize);
        cipher.CopyTo(packed, NonceSize + TagSize);
        return packed;
    }

    public string Decrypt(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return stored ?? "";
        // Values without a prefix are plain text (for example, written before encryption was enabled).
        if (stored.StartsWith(Prefix, StringComparison.Ordinal))
        {
            var rest = stored[Prefix.Length..];
            var colon = rest.IndexOf(':');
            if (colon < 0) throw new CryptographicException("Stored value is malformed.");
            var id = rest[..colon];
            // Try the key the value names first, then every other known key.
            var ordered = _keys.Where(k => KeyId(k) == id).Concat(_keys.Where(k => KeyId(k) != id));
            return Encoding.UTF8.GetString(DecryptWith(ordered, Convert.FromBase64String(rest[(colon + 1)..])));
        }
        if (stored.StartsWith(LegacyPrefix, StringComparison.Ordinal))
            return Encoding.UTF8.GetString(DecryptWith(_keys, Convert.FromBase64String(stored[LegacyPrefix.Length..])));
        return stored;
    }

    public byte[] DecryptBytes(byte[] packed) => DecryptWith(_keys, packed);

    // Tries each key in turn. AES-GCM rejects a wrong key, so the first key that opens the value is the right one.
    private static byte[] DecryptWith(IEnumerable<byte[]> keys, byte[] packed)
    {
        var nonce = packed[..NonceSize];
        var tag = packed[NonceSize..(NonceSize + TagSize)];
        var cipher = packed[(NonceSize + TagSize)..];
        foreach (var key in keys)
        {
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, TagSize);
            try
            {
                aes.Decrypt(nonce, cipher, tag, plain);
                return plain;
            }
            catch (CryptographicException) { /* not this key */ }
        }
        throw new CryptographicException("No known data key can open this value.");
    }
}
