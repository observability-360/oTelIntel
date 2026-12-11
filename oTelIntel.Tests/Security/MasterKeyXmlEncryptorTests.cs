using System.Xml.Linq;
using FluentAssertions;
using oTelIntel.Security;

namespace oTelIntel.Tests.Security;

public class MasterKeyXmlEncryptorTests
{
    [Fact]
    public void Encrypt_ThenDecrypt_RoundTripsTheElement()
    {
        var protector = new MasterKeyProtector("xml-master-key");
        var encryptor = new MasterKeyXmlEncryptor(protector);
        var decryptor = new MasterKeyXmlDecryptor(protector);

        var original = new XElement("key",
            new XAttribute("id", "abc"),
            new XElement("descriptor", "secret-material"));

        var info = encryptor.Encrypt(original);
        var decrypted = decryptor.Decrypt(info.EncryptedElement);

        XNode.DeepEquals(decrypted, original).Should().BeTrue();
    }

    [Fact]
    public void Encrypt_NamesTheMatchingDecryptorType()
    {
        var protector = new MasterKeyProtector("xml-master-key");
        var encryptor = new MasterKeyXmlEncryptor(protector);

        var info = encryptor.Encrypt(new XElement("key", "value"));

        info.DecryptorType.Should().Be(typeof(MasterKeyXmlDecryptor));
    }

    [Fact]
    public void Encrypt_DoesNotLeaveTheKeyMaterialInCleartext()
    {
        var protector = new MasterKeyProtector("xml-master-key");
        var encryptor = new MasterKeyXmlEncryptor(protector);

        var info = encryptor.Encrypt(new XElement("key", "super-secret-descriptor"));

        info.EncryptedElement.ToString().Should().NotContain("super-secret-descriptor");
    }
}
