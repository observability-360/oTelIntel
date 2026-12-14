namespace oTelIntel.Auth;

/// <summary>
/// Single-admin credential, bound from the <c>Auth</c> configuration section.
/// Supplied through vendor-neutral configuration (environment variable, Kubernetes Secret,
/// Docker secret, or local user-secrets) — never committed to source or stored in the database.
/// <see cref="PasswordHash"/> is a PBKDF2 hash produced by the <c>hash-password</c> console
/// command; a plaintext password is never configured.
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public string Username { get; set; } = string.Empty;

    /// <summary>PBKDF2 hash string (see <see cref="AdminPasswordHasher"/>). Not a plaintext password.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>
    /// True when both values are set: every page then requires a login. When neither is set the app
    /// runs without a login, which suits a single operator on a trusted machine.
    /// </summary>
    public bool IsEnabled => !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(PasswordHash);

    /// <summary>
    /// Only one of the two values is set. That is almost always a typo or a missing secret, so startup
    /// fails rather than silently running without a login.
    /// </summary>
    public bool IsPartiallyConfigured => string.IsNullOrWhiteSpace(Username) != string.IsNullOrWhiteSpace(PasswordHash);
}
