using FluentAssertions;
using Microsoft.Extensions.Logging.Testing;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;
using oTelIntel.Services;

namespace oTelIntel.Tests.Services;

/// <summary>
/// Analysis limited to a source directory. "Cloning" writes a fixed layout into the repo folder,
/// so no network or real clone is needed:
/// <code>
/// src/cart/cart.csproj        a service inside the source directory
/// src/api/go.mod              another
/// tools/cli/package.json      a service outside it
/// </code>
/// </summary>
public sealed class RepoAnalysisServiceSourcePathTests : IDisposable
{
    private const string Url = "https://github.com/org/repo.git";
    private const int RepoId = 7;

    private readonly string _reposBase = Path.Combine(Path.GetTempPath(), $"oti-source-{Guid.NewGuid():N}");
    private readonly FakeLogger<RepoAnalysisService> _logger = new();

    public void Dispose()
    {
        if (Directory.Exists(_reposBase))
            Directory.Delete(_reposBase, recursive: true);
    }

    private sealed class FakeGitService(string reposBase, FakeLogger<RepoAnalysisService> logger)
        : RepoAnalysisService(reposBase, new SqliteServiceRepository("Data Source=:memory:"), logger)
    {
        public Action<string> Layout { get; init; } = DefaultLayout;
        public int CloneCount { get; private set; }
        public List<Service>? Saved { get; private set; }

        protected override Task CloneOrPullAsync(string url, string path)
        {
            CloneCount++;
            Layout(path);
            return Task.CompletedTask;
        }

        protected override void SaveServices(int repoId, IReadOnlyList<Service> services) => Saved = [.. services];
    }

    private static void DefaultLayout(string repo)
    {
        WriteFile(repo, "src/cart/cart.csproj", "<Project />");
        WriteFile(repo, "src/api/go.mod", "module api");
        WriteFile(repo, "tools/cli/package.json", "{}");
    }

    private static void WriteFile(string repo, string relativePath, string content)
    {
        var full = Path.Combine(repo, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private FakeGitService Sut(Action<string>? layout = null) =>
        new(_reposBase, _logger) { Layout = layout ?? DefaultLayout };

    [Fact]
    public async Task AnalyseAsync_WithoutSourcePath_FindsServicesAcrossTheWholeRepo()
    {
        var sut = Sut();

        var result = await sut.AnalyseAsync(RepoId, Url);

        result.Should().Be(new RepoAnalysisService.AnalysisResult(true, 3));
        sut.Saved!.Select(s => s.Path).Should().BeEquivalentTo("src/cart", "src/api", "tools/cli");
    }

    [Theory]
    [InlineData("/src")]
    [InlineData("src")]
    [InlineData(@"\src\")]
    public async Task AnalyseAsync_WithSourcePath_OnlyFindsServicesInsideIt_WithRepoRelativePaths(string sourcePath)
    {
        var sut = Sut();

        var result = await sut.AnalyseAsync(RepoId, Url, sourcePath);

        result.Should().Be(new RepoAnalysisService.AnalysisResult(true, 2));
        sut.Saved!.Select(s => (s.Name, s.Path, s.Language)).Should().BeEquivalentTo(
            [("cart", "src/cart", "C#"), ("api", "src/api", "Go")]);
    }

    [Fact]
    public async Task AnalyseAsync_WhenSourcePathIsItselfAService_RecordsItWithItsRepoRelativePath()
    {
        var sut = Sut();

        var result = await sut.AnalyseAsync(RepoId, Url, "src/cart");

        result.Success.Should().BeTrue();
        sut.Saved.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { Name = "cart", Path = "src/cart", Language = "C#" });
    }

    [Fact]
    public async Task AnalyseAsync_WhenSourcePathMissing_FailsWithoutReplacingServices()
    {
        var sut = Sut();

        var result = await sut.AnalyseAsync(RepoId, Url, "/source");

        result.Should().Be(new RepoAnalysisService.AnalysisResult(
            false, 0, "Source directory 'source' was not found in the repository."));
        sut.Saved.Should().BeNull("the services from the last analysis are kept");
    }

    [Fact]
    public async Task AnalyseAsync_WhenSourcePathIsAFile_FailsAsNotFound()
    {
        var sut = Sut(repo => { DefaultLayout(repo); WriteFile(repo, "README", "not a directory"); });

        var result = await sut.AnalyseAsync(RepoId, Url, "README");

        result.ErrorMessage.Should().Be("Source directory 'README' was not found in the repository.");
    }

    [Theory]
    [InlineData("../other")]
    [InlineData("src/../../..")]
    [InlineData("C:/Windows")]
    public async Task AnalyseAsync_WithDisallowedStoredSourcePath_RefusesBeforeCloning(string sourcePath)
    {
        var sut = Sut();

        var result = await sut.AnalyseAsync(RepoId, Url, sourcePath);

        result.Success.Should().BeFalse();
        sut.CloneCount.Should().Be(0);
        sut.Saved.Should().BeNull();
    }

    [SkippableFact]
    public async Task AnalyseAsync_WhenSourcePathIsASymbolicLink_RefusesToFollowIt()
    {
        // A directory outside the clone that a malicious repo's symlink could point at.
        var outside = Directory.CreateDirectory(Path.Combine(_reposBase, "outside"));
        WriteFile(outside.FullName, "secret/secret.csproj", "<Project />");

        // Created before the analysis, not in the fake clone: a skip thrown there would be caught
        // by the service's clone error handling.
        var repo = Directory.CreateDirectory(Path.Combine(_reposBase, RepoId.ToString()));
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(repo.FullName, "src"), outside.FullName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Windows needs Developer Mode or elevation to create symbolic links.
            Skip.If(true, $"Cannot create a symbolic link here: {ex.Message}");
        }
        var sut = Sut(_ => { });

        var result = await sut.AnalyseAsync(RepoId, Url, "src");

        result.ErrorMessage.Should().Be(
            "Source directory 'src' is reached through a symbolic link, which analysis does not follow.");
        sut.Saved.Should().BeNull();
    }

    [Fact]
    public async Task AnalyseAsync_WithSourcePath_LogsTheNormalisedDirectory()
    {
        await Sut().AnalyseAsync(RepoId, Url, "/src/");

        _logger.Collector.GetSnapshot().Should().Contain(r =>
            r.Message == $"Analysis started for repo {RepoId} ({Url}), source directory src");
    }
}
