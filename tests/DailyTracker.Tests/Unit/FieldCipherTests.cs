using System.Security.Cryptography;
using DailyTracker.Api.Security;
using Xunit;

namespace DailyTracker.Tests.Unit;

public class FieldCipherTests
{
    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    [Fact]
    public void RoundTripRestoresPlainText()
    {
        var cipher = new FieldCipher(NewKey());
        const string text = "Fixed the import crash for empty rows (Ünïcode ok)";
        Assert.Equal(text, cipher.Decrypt(cipher.Encrypt(text)));
    }

    [Fact]
    public void EncryptedValueIsNotPlainTextAndCarriesPrefix()
    {
        var cipher = new FieldCipher(NewKey());
        var stored = cipher.Encrypt("secret project detail");
        Assert.StartsWith("enc:v1:", stored);
        Assert.DoesNotContain("secret project detail", stored);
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
        var bytes = Convert.FromBase64String(stored["enc:v1:".Length..]);
        bytes[^1] ^= 0x01;
        var tampered = "enc:v1:" + Convert.ToBase64String(bytes);
        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt(tampered));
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
}
