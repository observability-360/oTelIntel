using System.Security.Cryptography;
using System.Text;

namespace oTelIntel.Security;

/// <summary>
/// Symmetric encryption keyed by an operator-supplied master key (<c>Secrets:MasterKey</c>),
/// used to protect the Data Protection key ring at rest. Vendor-neutral and cross-platform:
/// AES-256-GCM with a per-payload PBKDF2-derived key (random salt) and a random nonce, so no
/// Windows-only DPAPI dependency. The master key is supplied via environment variable, Kubernetes
/// Secret, Docker secret, or user-secrets — never committed to source.
/// </summary>
/// <remarks>
/// Payload layout (then Base64-encoded): <c>salt(16) | nonce(12) | tag(16) | ciphertext</c>.
/// </remarks>
public sealed class MasterKeyProtector
{
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;        // AES-256
    private const int Iterations = 100_000; // PBKDF2 work factor

    private readonly byte[]? _masterKey;

    /// <summary>
    /// The most recently constructed protector. Used only as a fallback by
    /// <see cref="MasterKeyXmlDecryptor"/> when the Data Protection activator instantiates the
    /// decryptor with a null <see cref="IServiceProvider"/> (the framework permits this).
    /// </summary>
    public static MasterKeyProtector? Default { get; private set; }

    public MasterKeyProtector(string? masterKey)
    {
        _masterKey = string.IsNullOrWhiteSpace(masterKey) ? null : Encoding.UTF8.GetBytes(masterKey);
        Default = this;
    }

    /// <summary>True when a master key has been supplied.</summary>
    public bool IsConfigured => _masterKey is not null;

    public string Encrypt(string plaintext)
    {
        if (_masterKey is null)
            throw new InvalidOperationException("Master key is not configured; cannot encrypt.");

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(_masterKey, salt, Iterations, HashAlgorithmName.SHA256, KeySize);

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plainBytes, cipher, tag);

        var output = new byte[SaltSize + NonceSize + TagSize + cipher.Length];
        Buffer.BlockCopy(salt, 0, output, 0, SaltSize);
        Buffer.BlockCopy(nonce, 0, output, SaltSize, NonceSize);
        Buffer.BlockCopy(tag, 0, output, SaltSize + NonceSize, TagSize);
        Buffer.BlockCopy(cipher, 0, output, SaltSize + NonceSize + TagSize, cipher.Length);

        return Convert.ToBase64String(output);
    }

    public string Decrypt(string payload)
    {
        if (_masterKey is null)
            throw new InvalidOperationException("Master key is not configured; cannot decrypt.");

        var input = Convert.FromBase64String(payload);
        if (input.Length < SaltSize + NonceSize + TagSize)
            throw new CryptographicException("Master-key payload is too short to be valid.");

        var salt = new byte[SaltSize];
        var nonce = new byte[NonceSize];
        var tag = new byte[TagSize];
        var cipher = new byte[input.Length - SaltSize - NonceSize - TagSize];

        Buffer.BlockCopy(input, 0, salt, 0, SaltSize);
        Buffer.BlockCopy(input, SaltSize, nonce, 0, NonceSize);
        Buffer.BlockCopy(input, SaltSize + NonceSize, tag, 0, TagSize);
        Buffer.BlockCopy(input, SaltSize + NonceSize + TagSize, cipher, 0, cipher.Length);

        var key = Rfc2898DeriveBytes.Pbkdf2(_masterKey, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        var plain = new byte[cipher.Length];

        using (var aes = new AesGcm(key, TagSize))
            aes.Decrypt(nonce, cipher, tag, plain); // throws CryptographicException on wrong key/tamper

        return Encoding.UTF8.GetString(plain);
    }
}
