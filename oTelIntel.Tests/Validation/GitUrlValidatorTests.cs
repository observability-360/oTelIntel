using FluentAssertions;
using oTelIntel.Validation;

namespace oTelIntel.Tests.Validation;

public class GitUrlValidatorTests
{
    [Theory]
    [InlineData("https://github.com/org/repo.git")]
    [InlineData("https://internal-git.local/repo.git")]
    [InlineData("  https://host/repo.git  ")] // valid after trim
    public void Validate_WithAllowedHttpsUrl_ReturnsNull(string url)
    {
        GitUrlValidator.Validate(url).Should().BeNull();
        GitUrlValidator.IsValid(url).Should().BeTrue();
    }

    [Theory]
    [InlineData("http://internal-git.local/repo.git")]   // http no longer allowed (https-only)
    [InlineData("https://host/repo with space.git")]     // embedded whitespace
    [InlineData("ext::sh -c \"id\"")]                     // dangerous transport + whitespace
    [InlineData("file:///etc/passwd")]                    // local-file transport
    [InlineData("git@github.com:org/repo.git")]           // scp-style
    [InlineData("--upload-pack=/bin/sh")]                 // argument injection (leading dash)
    [InlineData("ssh://git@host/repo.git")]               // disallowed scheme
    [InlineData("https://host/repo\n.git")]               // control character
    [InlineData("/etc/passwd")]                           // bare local path
    [InlineData("C:\\repos\\thing")]                      // bare Windows path
    public void Validate_WithDisallowedUrl_ReturnsErrorMessage(string url)
    {
        GitUrlValidator.Validate(url).Should().NotBeNull();
        GitUrlValidator.IsValid(url).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WithEmptyOrNull_ReturnsErrorWithoutThrowing(string? url)
    {
        // [Required] owns the user-facing empty case; here we only assert no exception
        // and that an empty value is not treated as valid.
        GitUrlValidator.IsValid(url).Should().BeFalse();
    }
}
