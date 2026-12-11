using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;

namespace oTelIntel.Security;

/// <summary>
/// Reverses <see cref="MasterKeyXmlEncryptor"/>. The Data Protection activator instantiates this
/// type via its <c>.ctor(IServiceProvider)</c>; the framework permits a null provider, so we fall
/// back to <see cref="MasterKeyProtector.Default"/> when the master key cannot be resolved from DI.
/// The <c>.ctor(MasterKeyProtector)</c> overload exists for direct construction in tests.
/// </summary>
public sealed class MasterKeyXmlDecryptor : IXmlDecryptor
{
    private readonly MasterKeyProtector _protector;

    public MasterKeyXmlDecryptor(MasterKeyProtector protector) => _protector = protector;

    public MasterKeyXmlDecryptor(IServiceProvider? services)
        : this(services?.GetService<MasterKeyProtector>()
               ?? MasterKeyProtector.Default
               ?? throw new InvalidOperationException(
                   "Cannot decrypt the key ring: no master key protector is available.")) { }

    public XElement Decrypt(XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);

        var value = encryptedElement.Element(MasterKeyXmlEncryptor.ValueElementName)?.Value
            ?? throw new InvalidOperationException("Encrypted key element is missing its value.");

        var plaintext = _protector.Decrypt(value);
        return XElement.Parse(plaintext, LoadOptions.PreserveWhitespace);
    }
}
