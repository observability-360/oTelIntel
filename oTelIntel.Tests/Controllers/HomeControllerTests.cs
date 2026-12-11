using Dapper;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using oTelIntel.Controllers;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Security;
using oTelIntel.Tests.Data;
using oTelIntel.ViewModels;

namespace oTelIntel.Tests.Controllers;

/// <summary>
/// Tests for <see cref="HomeController"/>.
/// Each test class instance gets its own isolated in-memory SQLite database.
/// A single connection is kept open for the lifetime of the test to prevent
/// the in-memory database from being destroyed between Dapper calls.
/// </summary>
public sealed class HomeControllerTests : IDisposable
{
    private readonly string _connectionString;
    private readonly SqliteConnection _keepAlive;

    private readonly SqliteApplicationRepository _appRepo;
    private readonly SqliteRepoRepository        _repoRepo;
    private readonly ClusterRepository     _clusterRepo;
    private readonly SqliteVerificationRepository _verificationRepo;
    private readonly HomeController        _sut;

    public HomeControllerTests()
    {
        _connectionString = $"Data Source=HomeControllerTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
        DatabaseInitializer.Initialize(_connectionString);

        _appRepo     = new SqliteApplicationRepository(_connectionString);
        _repoRepo    = new SqliteRepoRepository(_connectionString);
        _clusterRepo = new ClusterRepository(
            new SqliteClusterMetadataRepository(_connectionString),
            new SqliteClusterSecretRepository(_connectionString, new DataProtectionSecretProtector(new EphemeralDataProtectionProvider())));
        _verificationRepo = new SqliteVerificationRepository(_connectionString);
        _sut         = new HomeController(_appRepo, _repoRepo, _clusterRepo, _verificationRepo);
    }

    public void Dispose() => _keepAlive.Dispose();

    // -------------------------------------------------------------------------
    // Empty database
    // -------------------------------------------------------------------------

    [Fact]
    public void About_ReturnsDefaultView()
    {
        var result = _sut.About() as ViewResult;

        result.Should().NotBeNull();
        result!.ViewName.Should().BeNull("the action should render Views/Home/About.cshtml by convention");
    }

    [Fact]
    public void Help_ReturnsDefaultView()
    {
        var result = _sut.Help() as ViewResult;

        result.Should().NotBeNull();
        result!.ViewName.Should().BeNull("the action should render Views/Home/Help.cshtml by convention");
    }

    [Fact]
    public void Index_WithNoData_ReturnsZeroCounts()
    {
        var result = _sut.Index() as ViewResult;

        result.Should().NotBeNull();
        var model = result!.Model as DashboardViewModel;
        model.Should().NotBeNull();
        model!.TotalApplications.Should().Be(0);
        model.ActiveApplications.Should().Be(0);
        model.TotalRepos.Should().Be(0);
        model.AnalysedRepos.Should().Be(0);
        model.TotalClusters.Should().Be(0);
        model.VerifiedClusters.Should().Be(0);
        model.RecentAnalyses.Should().BeEmpty();
        model.RecentVerifications.Should().BeEmpty();
    }

    // -------------------------------------------------------------------------
    // Applications
    // -------------------------------------------------------------------------

    [Fact]
    public void Index_WithMixOfActiveAndInactiveApplications_ReturnsCorrectTotals()
    {
        _appRepo.Insert(new oTelIntel.Models.Application { Name = "Alpha", IsActive = true  });
        _appRepo.Insert(new oTelIntel.Models.Application { Name = "Beta",  IsActive = true  });
        _appRepo.Insert(new oTelIntel.Models.Application { Name = "Gamma", IsActive = false });

        var model = GetModel();

        model.TotalApplications.Should().Be(3);
        model.ActiveApplications.Should().Be(2);
    }

    // -------------------------------------------------------------------------
    // Repos and Analyses
    // -------------------------------------------------------------------------

    [Fact]
    public void Index_WithRepos_ReturnsCorrectRepoAndAnalysedCounts()
    {
        _repoRepo.Insert(new oTelIntel.Models.Repo { Name = "RepoA", Url = "https://example.com/a" });
        var repoB = _repoRepo.Insert(new oTelIntel.Models.Repo { Name = "RepoB", Url = "https://example.com/b" });
        _repoRepo.SetLastAnalysedAt(repoB, DateTime.UtcNow);

        var model = GetModel();

        model.TotalRepos.Should().Be(2);
        model.AnalysedRepos.Should().Be(1);
    }

    [Fact]
    public void Index_WithAnalysedRepos_ReturnsRecentAnalysesOrderedByDescendingTimestamp()
    {
        var older = _repoRepo.Insert(new oTelIntel.Models.Repo { Name = "OldRepo", Url = "https://example.com/old" });
        var newer = _repoRepo.Insert(new oTelIntel.Models.Repo { Name = "NewRepo", Url = "https://example.com/new" });

        _repoRepo.SetLastAnalysedAt(older, DateTime.UtcNow.AddHours(-2));
        _repoRepo.SetLastAnalysedAt(newer, DateTime.UtcNow);

        var model = GetModel();

        model.RecentAnalyses.Should().HaveCount(2);
        model.RecentAnalyses[0].Name.Should().Be("NewRepo");
        model.RecentAnalyses[1].Name.Should().Be("OldRepo");
    }

    [Fact]
    public void Index_WithMoreThanFiveAnalysedRepos_ReturnsOnlyFiveMostRecent()
    {
        for (var i = 1; i <= 7; i++)
        {
            var id = _repoRepo.Insert(new oTelIntel.Models.Repo { Name = $"Repo{i}", Url = $"https://example.com/{i}" });
            _repoRepo.SetLastAnalysedAt(id, DateTime.UtcNow.AddMinutes(-i));
        }

        var model = GetModel();

        model.RecentAnalyses.Should().HaveCount(5);
    }

    // -------------------------------------------------------------------------
    // Clusters and Verifications
    // -------------------------------------------------------------------------

    [Fact]
    public void Index_WithClusters_ReturnsCorrectClusterAndVerifiedCounts()
    {
        var app = InsertApplication("App");
        _clusterRepo.Insert(new oTelIntel.Models.Cluster { Name = "ClusterA" });
        var clusterB = _clusterRepo.Insert(new oTelIntel.Models.Cluster { Name = "ClusterB" });
        _verificationRepo.InsertRun(app, clusterB, DateTime.UtcNow, true);

        var model = GetModel();

        model.TotalClusters.Should().Be(2);
        model.VerifiedClusters.Should().Be(1);
    }

    [Fact]
    public void Index_SameClusterVerifiedForTwoApplications_CountsClusterOnce()
    {
        var appA = InsertApplication("AppA");
        var appB = InsertApplication("AppB");
        var cluster = _clusterRepo.Insert(new oTelIntel.Models.Cluster { Name = "Shared" });
        _verificationRepo.InsertRun(appA, cluster, DateTime.UtcNow, true);
        _verificationRepo.InsertRun(appB, cluster, DateTime.UtcNow, true);

        GetModel().VerifiedClusters.Should().Be(1);
    }

    [Fact]
    public void Index_WithVerifications_ReturnsLatestPerPairOrderedByDescendingTimestamp()
    {
        var appA = InsertApplication("AppA");
        var appB = InsertApplication("AppB");
        var cluster = _clusterRepo.Insert(new oTelIntel.Models.Cluster { Name = "Shared" });

        _verificationRepo.InsertRun(appA, cluster, DateTime.UtcNow.AddHours(-3), true);
        _verificationRepo.InsertRun(appA, cluster, DateTime.UtcNow.AddHours(-1), false);
        _verificationRepo.InsertRun(appB, cluster, DateTime.UtcNow,              true);

        var recent = GetModel().RecentVerifications;

        recent.Select(v => (v.ApplicationName, v.ClusterName, v.Success)).Should().Equal(
            ("AppB", "Shared", true),
            ("AppA", "Shared", false));
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private DashboardViewModel GetModel()
    {
        var result = _sut.Index() as ViewResult;
        result.Should().NotBeNull();
        var model = result!.Model as DashboardViewModel;
        model.Should().NotBeNull();
        return model!;
    }

    private int InsertApplication(string name)
    {
        _appRepo.Insert(new oTelIntel.Models.Application { Name = name, IsActive = true });
        using var connection = new SqliteConnection(_connectionString);
        return connection.QuerySingle<int>("SELECT Id FROM Applications WHERE Name = @Name", new { Name = name });
    }
}
