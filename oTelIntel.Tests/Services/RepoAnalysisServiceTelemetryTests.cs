using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;
using oTelIntel.Services;

namespace oTelIntel.Tests.Services;

/// <summary>
/// Logging, spans and failure handling of <see cref="RepoAnalysisService"/>. Git and the database
/// are replaced through its protected seams, so no network or real clone is needed.
/// </summary>
public sealed class RepoAnalysisServiceTelemetryTests : IDisposable
{
    private const string Url = "https://github.com/org/repo.git";
    private const int RepoId = 41;

    private readonly string _reposBase = Path.Combine(Path.GetTempPath(), $"oti-analysis-{Guid.NewGuid():N}");
    private readonly FakeLogger<RepoAnalysisService> _logger = new();

    public void Dispose()
    {
        if (Directory.Exists(_reposBase))
            Directory.Delete(_reposBase, recursive: true);
    }

    /// <summary>
    /// Replaces git and the save. By default "cloning" writes one C# service into the repo folder.
    /// </summary>
    private sealed class FakeGitService(string reposBase, ILogger<RepoAnalysisService> logger)
        : RepoAnalysisService(reposBase, new SqliteServiceRepository("Data Source=:memory:"), logger)
    {
        public Exception? CloneFailure { get; init; }
        public Exception? SaveFailure { get; init; }
        public bool CreateRepoFolder { get; init; } = true;
        public List<Service> Saved { get; } = [];

        protected override Task CloneOrPullAsync(string url, string path)
        {
            if (CloneFailure is not null) throw CloneFailure;
            if (CreateRepoFolder)
            {
                var service = Directory.CreateDirectory(Path.Combine(path, "cart"));
                File.WriteAllText(Path.Combine(service.FullName, "cart.csproj"), "<Project />");
                File.WriteAllText(Path.Combine(service.FullName, "Program.cs"), "// no telemetry");
            }
            return Task.CompletedTask;
        }

        protected override void SaveServices(int repoId, IReadOnlyList<Service> services)
        {
            if (SaveFailure is not null) throw SaveFailure;
            Saved.AddRange(services);
        }
    }

    private IReadOnlyList<FakeLogRecord> Logs => _logger.Collector.GetSnapshot();

    [Fact]
    public async Task AnalyseAsync_WhenAllStepsSucceed_SavesServiceAndRecordsSpans()
    {
        using var spans = new SpanCollector();
        var sut = new FakeGitService(_reposBase, _logger);

        var result = await sut.AnalyseAsync(RepoId, Url);

        result.Should().Be(new RepoAnalysisService.AnalysisResult(true, 1));
        sut.Saved.Should().ContainSingle(s => s.Name == "cart" && s.Language == "C#");
        spans.Spans.Select(s => s.OperationName).Should().Equal(
            "RepoAnalysis.CloneOrPull", "RepoAnalysis.ScanForServices", "RepoAnalysis.InspectServices",
            "RepoAnalysis.SaveServices", "RepoAnalysis.Analyse");
        spans.Single("RepoAnalysis.Analyse").Status.Should().Be(ActivityStatusCode.Ok);
    }

    [Fact]
    public async Task AnalyseAsync_WhenCloneFails_ReturnsFailureAndLogsError()
    {
        var sut = new FakeGitService(_reposBase, _logger)
        {
            CloneFailure = new InvalidOperationException("fatal: repository not found")
        };

        var result = await sut.AnalyseAsync(RepoId, Url);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("Clone/pull failed: fatal: repository not found");
        Logs.Should().ContainSingle(r => r.Level == LogLevel.Error && r.Message.Contains("Clone/pull failed for repo 41"));
    }

    [Fact]
    public async Task AnalyseAsync_WhenGitErrorContainsCredentials_RedactsThemFromResultAndLogs()
    {
        var sut = new FakeGitService(_reposBase, _logger)
        {
            CloneFailure = new InvalidOperationException(
                "fatal: unable to access 'https://bob:hunter2@github.com/org/repo.git/': 403")
        };

        var result = await sut.AnalyseAsync(RepoId, "https://bob:hunter2@github.com/org/repo.git");

        result.ErrorMessage.Should().NotContain("hunter2").And.Contain("https://***@github.com");
        Logs.Should().NotContain(r => (r.Message + r.Exception).Contains("hunter2"));
    }

    [Fact]
    public async Task AnalyseAsync_WhenCloneFails_MarksCloneAndAnalysisSpansAsError()
    {
        using var spans = new SpanCollector();
        var sut = new FakeGitService(_reposBase, _logger) { CloneFailure = new TimeoutException("git clone timed out") };

        await sut.AnalyseAsync(RepoId, Url);

        spans.Single("RepoAnalysis.CloneOrPull").Status.Should().Be(ActivityStatusCode.Error);
        spans.Single("RepoAnalysis.Analyse").Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task AnalyseAsync_WhenRepoFolderMissing_ReturnsScanFailureAndLogsError()
    {
        using var spans = new SpanCollector();
        var sut = new FakeGitService(_reposBase, _logger) { CreateRepoFolder = false };

        var result = await sut.AnalyseAsync(RepoId, Url);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().StartWith("Scanning the repository for services failed");
        Logs.Should().ContainSingle(r => r.Level == LogLevel.Error && r.Exception is DirectoryNotFoundException);
        spans.Single("RepoAnalysis.ScanForServices").Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task AnalyseAsync_WhenSaveFails_ReturnsFailureInsteadOfThrowing()
    {
        var sut = new FakeGitService(_reposBase, _logger) { SaveFailure = new InvalidOperationException("database is locked") };

        var result = await sut.AnalyseAsync(RepoId, Url);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().StartWith("Saving the detected services failed");
    }

    [Fact]
    public async Task AnalyseAsync_WhenSaveFails_LogsErrorWithExceptionAndMarksSpan()
    {
        using var spans = new SpanCollector();
        var failure = new InvalidOperationException("database is locked");
        var sut = new FakeGitService(_reposBase, _logger) { SaveFailure = failure };

        await sut.AnalyseAsync(RepoId, Url);

        Logs.Should().ContainSingle(r => r.Level == LogLevel.Error && r.Exception == failure);
        spans.Single("RepoAnalysis.SaveServices").Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task AnalyseAsync_WithDisallowedUrl_LogsWarningWithRedactedUrl()
    {
        var sut = new FakeGitService(_reposBase, _logger);

        var result = await sut.AnalyseAsync(RepoId, "http://bob:hunter2@github.com/org/repo.git");

        result.Success.Should().BeFalse();
        Logs.Should().ContainSingle(r => r.Level == LogLevel.Warning && r.Message.Contains("http://***@github.com"));
        Logs.Should().NotContain(r => r.Message.Contains("hunter2"));
    }

    [Fact]
    public async Task InspectAsync_WithUnreadableFile_SkipsItAndLogsOneWarning()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_reposBase, "inspect"));
        File.WriteAllText(Path.Combine(dir.FullName, "Program.cs"), "using OpenTelemetry.Trace;");
        var locked = Path.Combine(dir.FullName, "Locked.cs");
        File.WriteAllText(locked, "// locked");

        OtelInspectorService.InspectionResult result;
        // An exclusive handle makes the file unreadable to the inspector.
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            result = await OtelInspectorService.InspectAsync(dir.FullName, "C#", _logger);

        result.Should().NotBeNull();
        Logs.Should().ContainSingle(r => r.Level == LogLevel.Warning && r.Message.StartsWith("Skipped 1 unreadable file(s)"));
    }
}
