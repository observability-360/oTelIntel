using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace oTelIntel.Validation;

/// <summary>
/// Central rule for what counts as an acceptable git repository URL for clone/pull.
///
/// Only <c>https</c> URLs are accepted. This deliberately rejects the dangerous git
/// transports (<c>ext::</c>, <c>file://</c>, <c>ssh://</c>, scp-style <c>user@host:path</c>,
/// bare local paths) and argument-injection shapes (values beginning with '-', or
/// containing whitespace/control characters) that would otherwise reach the git process.
///
/// This is the single source of truth: <see cref="GitUrlAttribute"/> uses it at the
/// MVC model-binding boundary, and the analysis service calls it again at the choke
/// point as defence in depth (a stored URL never passes through model validation).
/// </summary>
public static class GitUrlValidator
{
    /// <summary>True when the URL is an acceptable https clone target.</summary>
    public static bool IsValid(string? url) => Validate(url) is null;

    /// <summary>
    /// Returns null when valid, otherwise a human-readable reason for rejection.
    /// Never throws.
    /// </summary>
    public static string? Validate(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return "A repository URL is required.";

        // Trim is intentional: surrounding whitespace is a paste artefact, not part of the URL.
        var trimmed = url.Trim();

        // Embedded whitespace or control characters indicate a malformed or crafted value
        // (e.g. ext::sh -c "...", or an embedded newline). Reject before anything else.
        if (trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            return "The URL must not contain spaces or control characters.";

        // A leading '-' would be re-interpreted by git as an option (argument injection).
        if (trimmed.StartsWith('-'))
            return "The URL must not begin with '-'.";

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return "The URL must be an absolute https URL.";

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return "Only https repository URLs are allowed.";

        return null;
    }
}

/// <summary>
/// Validates a repository URL property against <see cref="GitUrlValidator"/> at the
/// MVC model-binding boundary. Empty/null is deferred to <c>[Required]</c> so the two
/// attributes do not both report on a missing value.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public sealed class GitUrlAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is not string s || string.IsNullOrWhiteSpace(s))
            return ValidationResult.Success; // [Required] owns the empty case

        var error = GitUrlValidator.Validate(s);
        if (error is null)
            return ValidationResult.Success;

        return validationContext.MemberName is { } member
            ? new ValidationResult(error, new[] { member })
            : new ValidationResult(error);
    }
}
