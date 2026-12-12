using System.Security.Cryptography;
using DailyTracker.Api.Security;
using Xunit;

namespace DailyTracker.Tests.Unit;

public class FieldCipherTests
{
    private static byte[] NewRaw() => RandomNumberGenerator.GetBytes(32);
    private static string NewKey() => Convert.ToBase64String(NewRaw());

    [Fact]
    public void RoundTripRestoresPlainText()
    {
        var cipher = new FieldCipher(NewKey());
        const string text = "Fixed the import crash for empty rows (Ünïcode ok)";
        Assert.Equal(text, cipher.Decrypt(cipher.Encrypt(text)));
    }

    [Fact]
    public void EncryptedValueIsNotPlainTextAndNamesItsKey()
    {
        var cipher = new FieldCipher(NewKey());
        var stored = cipher.Encrypt("secret project detail");
        Assert.StartsWith($"enc:v2:{cipher.CurrentKeyId}:", stored);
        Assert.DoesNotContain("secret project detail", stored);
    }

    [Fact]
    public void KeyIdIsAFingerprintNotTheKey()
    {
        var key = NewKey();
        var id = new FieldCipher(key).CurrentKeyId;
        Assert.Equal(8, id.Length);
        Assert.DoesNotContain(key, id);
    }

    [Fact]
    public void SameInputEncryptsDifferentlyEachTime()
    {
        var cipher = new FieldCipher(NewKey());
        Assert.NotEqual(cipher.Encrypt("same"), cipher.Encrypt("same"));
    }

    [Fact]
    public void TamperedCiphertextIsRejected()
    {
        var cipher = new FieldCipher(NewKey());
        var stored = cipher.Encrypt("do not modify");
        var head = stored[..(stored.LastIndexOf(':') + 1)];
        var bytes = Convert.FromBase64String(stored[head.Length..]);
        bytes[^1] ^= 0x01;
        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt(head + Convert.ToBase64String(bytes)));
    }

    [Fact]
    public void WrongKeyCannotDecrypt()
    {
        var stored = new FieldCipher(NewKey()).Encrypt("value");
        Assert.ThrowsAny<CryptographicException>(() => new FieldCipher(NewKey()).Decrypt(stored));
    }

    [Fact]
    public void PlainValuesWithoutPrefixPassThroughUnchanged()
    {
        var cipher = new FieldCipher(NewKey());
        Assert.Equal("written before encryption", cipher.Decrypt("written before encryption"));
    }

    [Fact]
    public void KeyMustBe32Bytes()
    {
        Assert.Throws<InvalidOperationException>(() => new FieldCipher(Convert.ToBase64String(new byte[16])));
    }

    [Fact]
    public void ValuesWrittenUnderAPreviousKeyStillReadAfterRotation()
    {
        var oldRaw = NewRaw();
        var oldCipher = new FieldCipher(Convert.ToBase64String(oldRaw));
        var stored = oldCipher.Encrypt("written before the rotation");

        // The new key is current; the old key is kept as a previous key until the re-encrypt has run.
        var rotated = new FieldCipher(NewKey(), [Convert.ToBase64String(oldRaw)]);
        Assert.Equal("written before the rotation", rotated.Decrypt(stored));
        Assert.NotEqual(oldCipher.CurrentKeyId, rotated.CurrentKeyId);
    }

    [Fact]
    public void NewValuesUseTheCurrentKeyAfterRotation()
    {
        var oldRaw = NewRaw();
        var newRaw = NewRaw();
        var rotated = new FieldCipher(Convert.ToBase64String(newRaw), [Convert.ToBase64String(oldRaw)]);
        var stored = rotated.Encrypt("new value");
        Assert.StartsWith($"enc:v2:{rotated.CurrentKeyId}:", stored);

        // Written under the new key: the new key alone reads it, the old key alone does not.
        Assert.Equal("new value", new FieldCipher(Convert.ToBase64String(newRaw)).Decrypt(stored));
        Assert.ThrowsAny<CryptographicException>(() => new FieldCipher(Convert.ToBase64String(oldRaw)).Decrypt(stored));
    }

    [Fact]
    public void LegacyV1ValuesStillReadWithTheirKey()
    {
        var raw = NewRaw();
        var cipher = new FieldCipher(Convert.ToBase64String(raw));
        // A value written by the earlier single-key format: "enc:v1:" + base64(nonce | tag | ciphertext).
        var v2 = cipher.Encrypt("legacy text");
        var packed = Convert.FromBase64String(v2[(v2.LastIndexOf(':') + 1)..]);
        var legacy = "enc:v1:" + Convert.ToBase64String(packed);
        Assert.Equal("legacy text", cipher.Decrypt(legacy));
    }

    [Fact]
    public void BytesRoundTripAndReadUnderPreviousKey()
    {
        var oldRaw = NewRaw();
        var data = RandomNumberGenerator.GetBytes(512);
        var packed = new FieldCipher(Convert.ToBase64String(oldRaw)).EncryptBytes(data);
        var rotated = new FieldCipher(NewKey(), [Convert.ToBase64String(oldRaw)]);
        Assert.Equal(data, rotated.DecryptBytes(packed));
    }

    [Fact]
    public void PreviousKeysAreIgnoredWhenBlankOrDuplicateOfCurrent()
    {
        var key = NewKey();
        var cipher = new FieldCipher(key, [" ", key]);
        Assert.Equal("ok", cipher.Decrypt(cipher.Encrypt("ok")));
    }
}
