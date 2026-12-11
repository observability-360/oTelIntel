using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Services;

namespace oTelIntel.Tests.Services;

public class RepoAnalysisServiceUrlValidationTests
{
    private static RepoAnalysisService CreateSut() =>
        // :memory: store is never touched — a disallowed URL is rejected before any work.
        new(Path.GetTempPath(), new SqliteServiceRepository("Data Source=:memory:"),
            NullLogger<RepoAnalysisService>.Instance);

    [Theory]
    [InlineData("ext::sh -c \"id\"")]
    [InlineData("file:///etc/passwd")]
    [InlineData("--upload-pack=/bin/sh")]
    [InlineData("ssh://git@host/repo.git")]
    public async Task AnalyseAsync_WithDisallowedUrl_ReturnsFailureWithoutCloning(string url)
    {
        var sut = CreateSut();

        var result = await sut.AnalyseAsync(repoId: 1, repoUrl: url);

        result.Success.Should().BeFalse();
        result.ServicesFound.Should().Be(0);
        result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void BuildCloneArguments_PassesUrlAndPathAsDiscreteArgv()
    {
        var args = RepoAnalysisService.BuildCloneArguments(
            "https://github.com/org/repo.git", @"C:\repos\1");

        // Each value is a separate, unparsed argv element — no interpolated arg string.
        args.Should().Equal("clone", "https://github.com/org/repo.git", @"C:\repos\1");
    }
}
