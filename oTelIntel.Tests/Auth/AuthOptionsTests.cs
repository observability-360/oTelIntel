using FluentAssertions;
using oTelIntel.Auth;

namespace oTelIntel.Tests.Auth;

public class AuthOptionsTests
{
    [Theory]
    [InlineData("admin", "hash", true, false)]
    [InlineData("", "", false, false)]
    [InlineData("  ", " ", false, false)]
    [InlineData("admin", "", false, true)]
    [InlineData("", "hash", false, true)]
    public void IsEnabled_And_IsPartiallyConfigured_FollowWhichValuesAreSet(
        string username, string passwordHash, bool expectedEnabled, bool expectedPartial)
    {
        var options = new AuthOptions { Username = username, PasswordHash = passwordHash };

        options.IsEnabled.Should().Be(expectedEnabled);
        options.IsPartiallyConfigured.Should().Be(expectedPartial);
    }
}
