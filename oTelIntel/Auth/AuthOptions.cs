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
}
