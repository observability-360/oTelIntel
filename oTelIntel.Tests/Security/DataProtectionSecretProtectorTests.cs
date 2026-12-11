using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using oTelIntel.Security;

namespace oTelIntel.Tests.Security;

public class DataProtectionSecretProtectorTests
{
    private static ISecretProtector CreateSut() =>
        new DataProtectionSecretProtector(new EphemeralDataProtectionProvider());

    [Fact]
    public void Protect_ThenUnprotect_ReturnsOriginal()
    {
        var sut = CreateSut();
        const string kubeconfig = "apiVersion: v1\nkind: Config\nclusters: []";

        var roundTripped = sut.Unprotect(sut.Protect(kubeconfig));

        roundTripped.Should().Be(kubeconfig);
    }

    [Fact]
    public void Protect_ProducesCiphertextThatDoesNotContainThePlaintext()
    {
        var sut = CreateSut();

        var ciphertext = sut.Protect("secret-token-12345");

        ciphertext.Should().NotBeNull();
        ciphertext.Should().NotContain("secret-token-12345");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Protect_NullOrEmpty_ReturnsNull(string? input)
    {
        CreateSut().Protect(input).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Unprotect_NullOrEmpty_ReturnsNull(string? input)
    {
        CreateSut().Unprotect(input).Should().BeNull();
    }

    [Fact]
    public void Unprotect_WithLegacyPlaintext_ReturnsItUnchanged()
    {
        var sut = CreateSut();
        const string legacyPlaintext = "apiVersion: v1\nkind: Config\n# never encrypted";

        var result = sut.Unprotect(legacyPlaintext);

        result.Should().Be(legacyPlaintext);
    }

    [Fact]
    public void IsProtected_DistinguishesCiphertextFromPlaintext()
    {
        var sut = CreateSut();
        var ciphertext = sut.Protect("real secret")!;

        sut.IsProtected(ciphertext).Should().BeTrue();
        sut.IsProtected("apiVersion: v1\nkind: Config").Should().BeFalse();
        sut.IsProtected(null).Should().BeFalse();
        sut.IsProtected("").Should().BeFalse();
    }
}
