using Microsoft.AspNetCore.Identity;

namespace oTelIntel.Auth;

/// <summary>
/// Produces and verifies PBKDF2 password hashes using ASP.NET Core's <see cref="PasswordHasher{T}"/>
/// (salted, iterated, constant-time verification). Shared by the <c>hash-password</c> console command,
/// the runtime authenticator, and the tests, so all three agree on the format.
/// </summary>
public static class AdminPasswordHasher
{
    // PasswordHasher requires a TUser type parameter but never uses the instance for hashing.
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object Subject = new();

    public static string Hash(string password) => Hasher.HashPassword(Subject, password);

    /// <summary>Constant-time verify. Returns false for a malformed stored hash rather than throwing.</summary>
    public static bool Verify(string hashedPassword, string providedPassword)
    {
        try
        {
            return Hasher.VerifyHashedPassword(Subject, hashedPassword, providedPassword)
                != PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            return false; // stored hash is not a valid hash string
        }
    }
}
