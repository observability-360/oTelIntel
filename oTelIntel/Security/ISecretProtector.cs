using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace oTelIntel.Security;

/// <summary>
/// Field-level encryption for secrets stored at rest (currently cluster kubeconfigs). A thin,
/// unit-testable seam over ASP.NET Core Data Protection so call sites don't depend on the framework
/// type. Decryption is <b>tolerant of legacy plaintext</b> written before encryption was introduced.
/// </summary>
public interface ISecretProtector
{
    /// <summary>Encrypts <paramref name="plaintext"/>. <c>null</c>/empty input returns <c>null</c>.</summary>
    string? Protect(string? plaintext);

    /// <summary>
    /// Decrypts <paramref name="protectedValue"/>. <c>null</c>/empty returns <c>null</c>. A value that
    /// cannot be decrypted is treated as legacy plaintext and returned unchanged (never throws).
    /// </summary>
    string? Unprotect(string? protectedValue);

    /// <summary>True when <paramref name="value"/> is ciphertext produced by this protector.</summary>
    bool IsProtected(string? value);
}

/// <summary>
/// <see cref="ISecretProtector"/> backed by an <see cref="IDataProtector"/> with purpose string
/// <c>oTelIntel.ClusterKubeConfig</c>.
/// </summary>
public sealed class DataProtectionSecretProtector : ISecretProtector
{
    public const string Purpose = "oTelIntel.ClusterKubeConfig";

    private readonly IDataProtector _protector;

    public DataProtectionSecretProtector(IDataProtectionProvider provider)
        => _protector = provider.CreateProtector(Purpose);

    public string? Protect(string? plaintext)
        => string.IsNullOrEmpty(plaintext) ? null : _protector.Protect(plaintext);

    public string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue))
            return null;
        try
        {
            return _protector.Unprotect(protectedValue);
        }
        catch (CryptographicException)
        {
            // Legacy plaintext written before encryption was introduced — return as-is.
            return protectedValue;
        }
    }

    public bool IsProtected(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        try
        {
            _protector.Unprotect(value);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
