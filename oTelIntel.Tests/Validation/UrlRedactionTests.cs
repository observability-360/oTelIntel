using FluentAssertions;
using oTelIntel.Validation;

namespace oTelIntel.Tests.Validation;

public class UrlRedactionTests
{
    [Theory]
    [InlineData("https://user:s3cret@github.com/org/repo.git", "https://***@github.com/org/repo.git")]
    [InlineData("https://ghp_token@github.com/org/repo.git",   "https://***@github.com/org/repo.git")]
    [InlineData("HTTP://user:pw@host/repo",                    "HTTP://***@host/repo")]
    public void Redact_UrlWithCredentials_MasksThem(string url, string expected)
    {
        UrlRedaction.Redact(url).Should().Be(expected);
    }

    [Fact]
    public void Redact_PasswordContainingAt_MasksAllOfIt()
    {
        UrlRedaction.Redact("https://user:p@ss@host/repo").Should().Be("https://***@host/repo");
    }

    [Theory]
    [InlineData("https://github.com/org/repo.git")]
    [InlineData("https://github.com/org/repo.git and mail me at someone@example.com")]
    [InlineData("https://host/path/with@sign")]
    public void Redact_WithoutCredentials_LeavesTextUnchanged(string text)
    {
        UrlRedaction.Redact(text).Should().Be(text);
    }

    [Fact]
    public void Redact_GitErrorText_MasksEveryUrlAndKeepsTheRest()
    {
        const string stderr =
            "Cloning into 'x'...\nfatal: unable to access 'https://bob:hunter2@git.example.com/a.git/': " +
            "Could not resolve host\nremote: see https://alice:pw@git.example.com/b";

        UrlRedaction.Redact(stderr).Should().Be(
            "Cloning into 'x'...\nfatal: unable to access 'https://***@git.example.com/a.git/': " +
            "Could not resolve host\nremote: see https://***@git.example.com/b");
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    public void Redact_NullOrEmpty_ReturnsEmpty(string? text, string expected)
    {
        UrlRedaction.Redact(text).Should().Be(expected);
    }
}
