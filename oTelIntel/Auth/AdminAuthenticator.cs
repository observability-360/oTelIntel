using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace oTelIntel.Auth;

public interface IAdminAuthenticator
{
    /// <summary>True when a username and password hash are configured.</summary>
    bool IsConfigured { get; }

    /// <summary>The configured admin username (for building the signed-in identity).</summary>
    string Username { get; }

    /// <summary>Validates a username/password pair against the configured credential.</summary>
    bool Validate(string username, string password);
}

/// <summary>
/// Validates the single admin credential. Password verification is constant-time (via
/// <see cref="AdminPasswordHasher"/>); the password hash is always evaluated even when the username
/// does not match, so login timing does not reveal whether the username was correct.
/// </summary>
public sealed class AdminAuthenticator(IOptions<AuthOptions> options) : IAdminAuthenticator
{
    private readonly AuthOptions _options = options.Value;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.Username) && !string.IsNullOrWhiteSpace(_options.PasswordHash);

    public string Username => _options.Username;

    public bool Validate(string username, string password)
    {
        if (!IsConfigured || string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            return false;

        var usernameMatches = FixedTimeEquals(username, _options.Username);
        // Always run the hash verification regardless of the username result (avoids timing oracle).
        var passwordMatches = AdminPasswordHasher.Verify(_options.PasswordHash, password);

        return usernameMatches && passwordMatches;
    }

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
