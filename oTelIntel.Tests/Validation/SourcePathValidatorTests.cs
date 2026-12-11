using System.Text.RegularExpressions;
using FluentAssertions;
using oTelIntel.Validation;

namespace oTelIntel.Tests.Validation;

public class SourcePathValidatorTests
{
    [Theory]
    [InlineData("/src", "src")]
    [InlineData("src", "src")]
    [InlineData("src/", "src")]
    [InlineData(@"\src\api\", "src/api")]
    [InlineData("  /src/api  ", "src/api")]
    [InlineData("services/cart.v2", "services/cart.v2")]
    public void Normalise_WithTypedPath_ReturnsForwardSlashedPathWithoutOuterSlashes(string raw, string expected)
    {
        SourcePathValidator.Normalise(raw).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/")]
    [InlineData(@"\\")]
    public void Normalise_WithEmptyOrOnlySlashes_ReturnsNull(string? raw)
    {
        SourcePathValidator.Normalise(raw).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]                  // whole repository
    [InlineData("")]
    [InlineData("/")]
    [InlineData("/src")]
    [InlineData(@"src\api")]
    [InlineData("deploy/my_service-1.0")]
    [InlineData("..hidden")]            // dots inside a name are not a traversal
    public void Validate_WithAcceptablePath_ReturnsNull(string? raw)
    {
        SourcePathValidator.Validate(raw).Should().BeNull();
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../other-repo")]
    [InlineData("src/../../etc")]
    [InlineData(@"src\..\..")]
    [InlineData("./src")]
    [InlineData("src/./api")]
    public void Validate_WithDotSegment_ReturnsError(string raw)
    {
        SourcePathValidator.Validate(raw).Should().Contain("'.' or '..'");
    }

    [Theory]
    [InlineData("C:/Windows")]          // drive letter
    [InlineData("src:stream")]          // NTFS alternate data stream
    [InlineData("my src")]              // whitespace
    [InlineData("src/*")]               // wildcard
    [InlineData("src\napi")]            // control character
    [InlineData("sr€")]                 // non-ASCII
    public void Validate_WithDisallowedCharacter_ReturnsError(string raw)
    {
        SourcePathValidator.Validate(raw).Should().Contain("may only contain");
    }

    [Fact]
    public void Validate_WithEmptySegment_ReturnsError()
    {
        SourcePathValidator.Validate("src//api").Should().Contain("empty segments");
    }

    [Fact]
    public void Validate_WhenLongerThanMaxLength_ReturnsError()
    {
        SourcePathValidator.Validate(new string('a', SourcePathValidator.MaxLength + 1)).Should().Contain("cannot exceed");
    }

    [Theory]
    [InlineData("/src/api")]
    [InlineData(@"\src\api")]
    [InlineData("deploy/my_service-1.0")]
    [InlineData("  /src  ")]
    public void AllowedCharactersPattern_MatchesEveryValidPath(string raw)
    {
        Regex.IsMatch(raw, SourcePathValidator.AllowedCharactersPattern).Should().BeTrue();
    }

    [Theory]
    [InlineData("C:/Windows")]
    [InlineData("my src")]
    public void AllowedCharactersPattern_RejectsDisallowedCharacters(string raw)
    {
        Regex.IsMatch(raw, SourcePathValidator.AllowedCharactersPattern).Should().BeFalse();
    }
}
