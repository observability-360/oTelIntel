using System.Security.Cryptography;
using FluentAssertions;
using oTelIntel.Security;

namespace oTelIntel.Tests.Security;

public class MasterKeyProtectorTests
{
    [Fact]
    public void Encrypt_ThenDecrypt_ReturnsOriginal()
    {
        var sut = new MasterKeyProtector("correct horse battery staple");
        const string plaintext = "apiVersion: v1\nkind: Config\nusers:\n- name: admin";

        var roundTripped = sut.Decrypt(sut.Encrypt(plaintext));

        roundTripped.Should().Be(plaintext);
    }

    [Fact]
    public void Encrypt_ProducesDifferentCiphertextEachCall_DueToRandomSaltAndNonce()
    {
        var sut = new MasterKeyProtector("a-master-key");

        var first = sut.Encrypt("same input");
        var second = sut.Encrypt("same input");

        first.Should().NotBe(second);
    }

    [Fact]
    public void Decrypt_WithWrongMasterKey_ThrowsCryptographicException()
    {
        var encryptor = new MasterKeyProtector("key-A");
        var payload = encryptor.Encrypt("secret");
        var decryptorWithWrongKey = new MasterKeyProtector("key-B");

        var act = () => decryptorWithWrongKey.Decrypt(payload);

        act.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void IsConfigured_WhenMasterKeyMissingOrBlank_ReportsUnconfigured()
    {
        new MasterKeyProtector(null).IsConfigured.Should().BeFalse();
        new MasterKeyProtector("   ").IsConfigured.Should().BeFalse();
        new MasterKeyProtector("set").IsConfigured.Should().BeTrue();
    }

    [Fact]
    public void Encrypt_WhenUnconfigured_Throws()
    {
        var sut = new MasterKeyProtector(null);

        var act = () => sut.Encrypt("anything");

        act.Should().Throw<InvalidOperationException>();
    }
}
