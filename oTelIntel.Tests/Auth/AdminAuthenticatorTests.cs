using FluentAssertions;
using Microsoft.Extensions.Options;
using oTelIntel.Auth;

namespace oTelIntel.Tests.Auth;

public class AdminAuthenticatorTests
{
    private const string Username = "admin";
    private const string Password = "correct horse battery staple";

    private static AdminAuthenticator Create(string username, string passwordHash) =>
        new(Options.Create(new AuthOptions { Username = username, PasswordHash = passwordHash }));

    [Fact]
    public void Validate_WithCorrectUsernameAndPassword_ReturnsTrue()
    {
        var sut = Create(Username, AdminPasswordHasher.Hash(Password));

        sut.Validate(Username, Password).Should().BeTrue();
    }

    [Fact]
    public void Validate_WithWrongPassword_ReturnsFalse()
    {
        var sut = Create(Username, AdminPasswordHasher.Hash(Password));

        sut.Validate(Username, "wrong password").Should().BeFalse();
    }

    [Fact]
    public void Validate_WithWrongUsername_ReturnsFalse()
    {
        var sut = Create(Username, AdminPasswordHasher.Hash(Password));

        sut.Validate("intruder", Password).Should().BeFalse();
    }

    [Theory]
    [InlineData("", "pw")]
    [InlineData("admin", "")]
    public void Validate_WithEmptyInput_ReturnsFalse(string username, string password)
    {
        var sut = Create(Username, AdminPasswordHasher.Hash(Password));

        sut.Validate(username, password).Should().BeFalse();
    }

    [Fact]
    public void Validate_WhenUnconfigured_ReturnsFalse()
    {
        var sut = Create(username: "", passwordHash: "");

        sut.IsConfigured.Should().BeFalse();
        sut.Validate(Username, Password).Should().BeFalse();
    }

    [Fact]
    public void Validate_WithMalformedStoredHash_ReturnsFalseWithoutThrowing()
    {
        var sut = Create(Username, "not-a-real-hash");

        var act = () => sut.Validate(Username, Password);

        act.Should().NotThrow();
        act().Should().BeFalse();
    }
}
