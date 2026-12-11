using System.ComponentModel.DataAnnotations;

namespace oTelIntel.Validation;

/// <summary>
/// Central rule for a repository's source directory: the subdirectory, relative to the repo root,
/// that analysis is limited to. Stored normalised (forward slashes, no leading or trailing slash),
/// with null meaning the whole repository.
///
/// The value becomes part of a filesystem path, so anything that could leave the clone is
/// rejected: <c>..</c> and <c>.</c> segments, drive letters and colons, and any character outside
/// a conservative set. <see cref="SourcePathAttribute"/> applies it at the MVC boundary and the
/// analysis service applies it again, because a stored value never passes through model validation.
/// </summary>
public static class SourcePathValidator
{
    public const int MaxLength = 260;

    /// <summary>
    /// Characters a raw value may contain, for client-side validation. Backslashes are accepted
    /// because Windows users type them, and surrounding whitespace because it is pasted; both are
    /// handled by <see cref="Normalise"/>.
    /// </summary>
    public const string AllowedCharactersPattern = @"^\s*[A-Za-z0-9._\-/\\]*\s*$";

    /// <summary>
    /// Converts what a user typed ("/src", "src/", "\src\api") to the stored form ("src",
    /// "src/api"). Returns null for an empty value or one that is only slashes. Does not validate.
    /// </summary>
    public static string? Normalise(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var normalised = raw.Trim().Replace('\\', '/').Trim('/');
        return normalised.Length == 0 ? null : normalised;
    }

    /// <summary>
    /// Returns null when the value is acceptable (including empty, meaning the whole repository),
    /// otherwise a human-readable reason. Accepts raw or normalised input. Never throws.
    /// </summary>
    public static string? Validate(string? raw)
    {
        var path = Normalise(raw);
        if (path is null)
            return null;

        if (path.Length > MaxLength)
            return $"The source directory cannot exceed {MaxLength} characters.";

        if (!path.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/'))
            return "The source directory may only contain letters, digits, '.', '_', '-' and '/'.";

        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0)
                return "The source directory must not contain empty segments ('//').";
            if (segment is "." or "..")
                return "The source directory must not contain '.' or '..' segments.";
        }

        return null;
    }
}

/// <summary>
/// Validates an optional source directory against <see cref="SourcePathValidator"/> at the MVC
/// model-binding boundary. An empty value is valid: it means the whole repository.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public sealed class SourcePathAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        var error = SourcePathValidator.Validate(value as string);
        if (error is null)
            return ValidationResult.Success;

        return validationContext.MemberName is { } member
            ? new ValidationResult(error, new[] { member })
            : new ValidationResult(error);
    }
}
