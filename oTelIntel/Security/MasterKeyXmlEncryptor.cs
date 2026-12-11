using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace oTelIntel.Security;

/// <summary>
/// Encrypts Data Protection key-ring XML elements at rest using the operator master key
/// (see <see cref="MasterKeyProtector"/>). Registered as <c>KeyManagementOptions.XmlEncryptor</c>
/// only when a master key is configured. The matching decryptor is <see cref="MasterKeyXmlDecryptor"/>.
/// </summary>
public sealed class MasterKeyXmlEncryptor(MasterKeyProtector protector) : IXmlEncryptor
{
    internal const string ElementName = "encryptedKey";
    internal const string ValueElementName = "value";

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);

        var cipher = protector.Encrypt(plaintextElement.ToString(SaveOptions.DisableFormatting));

        var encrypted = new XElement(ElementName,
            new XComment(" Encrypted at rest with the oTelIntel master key (Secrets:MasterKey). "),
            new XElement(ValueElementName, cipher));

        return new EncryptedXmlInfo(encrypted, typeof(MasterKeyXmlDecryptor));
    }
}
