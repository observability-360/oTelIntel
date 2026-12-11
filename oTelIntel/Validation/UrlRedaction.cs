using System.Text.RegularExpressions;

namespace oTelIntel.Validation;

/// <summary>
/// Removes credentials from URLs before they are logged or shown. Repository URLs may carry them
/// (https://user:token@host/repo is a valid clone URL), and git repeats the URL in its error output.
/// </summary>
public static partial class UrlRedaction
{
    public const string Mask = "***";

    /// <summary>
    /// Replaces the user-info part of every http(s) URL in <paramref name="text"/> with
    /// <see cref="Mask"/>, keeping the rest of the text. Null or empty text is returned as-is.
    /// </summary>
    public static string Redact(string? text) =>
        string.IsNullOrEmpty(text) ? text ?? string.Empty : UserInfo().Replace(text, $"$1{Mask}@");

    // Scheme, then everything up to the last '@' before the host — stopping at characters that end
    // the authority, so an '@' later in the path or in following text is not taken as user info.
    // Greedy, so a password containing a raw '@' is masked whole.
    [GeneratedRegex(@"(https?://)[^/\s?#]+@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserInfo();
}
