using System.ComponentModel.DataAnnotations;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using oTelIntel.Controllers;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;
using oTelIntel.Services;
using oTelIntel.ViewModels;

namespace oTelIntel.Tests.Controllers;

/// <summary>
/// How <see cref="ReposController"/> stores a repository's source directory and hands it to
/// analysis. Each instance gets its own in-memory SQLite database.
/// </summary>
public sealed class ReposControllerSourcePathTests : IDisposable
{
    private const string Url = "https://example.com/org/repo";

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
    }

    /// <summary>Records the source directory analysis was asked for, without cloning anything.</summary>
    private sealed class RecordingAnalysisService(string connectionString)
        : RepoAnalysisService(Path.GetTempPath(), new SqliteServiceRepository(connectionString),
            NullLogger<RepoAnalysisService>.Instance)
    {
        public List<string?> SourcePaths { get; } = [];

        protected override Task<AnalysisResult> ExecuteCoreAsync(
            int repoId, string repoUrl, string? sourcePath, CancellationToken cancellationToken)
        {
            SourcePaths.Add(sourcePath);
            return Task.FromResult(new AnalysisResult(true, 0));
        }
    }

    private readonly SqliteConnection _keepAlive;
    private readonly SqliteRepoRepository _repoRepo;
    private readonly RecordingAnalysisService _analysis;
    private readonly ReposController _sut;

    public ReposControllerSourcePathTests()
    {
        var cs = $"Data Source=ReposControllerSourcePathTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(cs);
        _keepAlive.Open();
        DatabaseInitializer.Initialize(cs);

        _repoRepo = new SqliteRepoRepository(cs);
        _analysis = new RecordingAnalysisService(cs);
        _sut = new ReposController(
            new SqliteApplicationRepository(cs),
            _repoRepo,
            new SqliteApplicationRepoRepository(cs),
            new SqliteServiceRepository(cs),
            _analysis)
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new NullTempDataProvider())
        };
    }

    public void Dispose() => _keepAlive.Dispose();

    [Theory]
    [InlineData("/src/", "src")]
    [InlineData(@"\src\api", "src/api")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public async Task Create_WithSourcePath_StoresNormalisedPath(string? typed, string? expected)
    {
        await _sut.Create(new CreateRepoViewModel { Name = "Repo", Url = Url, SourcePath = typed, AnalyseNow = false });

        _repoRepo.GetAll().Single().SourcePath.Should().Be(expected);
    }

    [Fact]
    public async Task Create_WithAnalyseNow_AnalysesOnlyTheNormalisedSourcePath()
    {
        await _sut.Create(new CreateRepoViewModel { Name = "Repo", Url = Url, SourcePath = "/src/", AnalyseNow = true });

        _analysis.SourcePaths.Should().Equal("src");
    }

    [Fact]
    public void Edit_Get_ShowsStoredSourcePath()
    {
        var id = _repoRepo.Insert(new Repo { Name = "Repo", Url = Url, SourcePath = "src/api" });

        var model = (EditRepoViewModel)((ViewResult)_sut.Edit(id)).Model!;

        model.SourcePath.Should().Be("src/api");
    }

    [Theory]
    [InlineData("/services/", "services")]
    [InlineData("  ", null)]
    public void Edit_Post_StoresNormalisedPath(string typed, string? expected)
    {
        var id = _repoRepo.Insert(new Repo { Name = "Repo", Url = Url, SourcePath = "src" });

        _sut.Edit(new EditRepoViewModel { Id = id, Name = "Repo", Url = Url, SourcePath = typed });

        _repoRepo.GetById(id)!.SourcePath.Should().Be(expected);
    }

    [Fact]
    public async Task Analyse_UsesStoredSourcePath()
    {
        var id = _repoRepo.Insert(new Repo { Name = "Repo", Url = Url, SourcePath = "src" });

        await _sut.Analyse(id);

        _analysis.SourcePaths.Should().Equal("src");
    }

    // Model binding runs these attributes in the app. Unit-testing the controller bypasses it,
    // so the view models' rules are checked directly.

    [Theory]
    [InlineData("../other")]
    [InlineData("C:/Windows")]
    [InlineData("src/./api")]
    public void ViewModels_WithDisallowedSourcePath_FailValidation(string sourcePath)
    {
        Validate(new CreateRepoViewModel { Name = "Repo", Url = Url, SourcePath = sourcePath })
            .Should().Contain(r => r.MemberNames.Contains(nameof(CreateRepoViewModel.SourcePath)));
        Validate(new EditRepoViewModel { Name = "Repo", Url = Url, SourcePath = sourcePath })
            .Should().Contain(r => r.MemberNames.Contains(nameof(EditRepoViewModel.SourcePath)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@" \src\api\ ")]
    public void ViewModels_WithAcceptableSourcePath_PassValidation(string? sourcePath)
    {
        Validate(new CreateRepoViewModel { Name = "Repo", Url = Url, SourcePath = sourcePath }).Should().BeEmpty();
        Validate(new EditRepoViewModel { Name = "Repo", Url = Url, SourcePath = sourcePath }).Should().BeEmpty();
    }

    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }
}
