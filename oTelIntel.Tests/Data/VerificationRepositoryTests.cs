using Dapper;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;
using oTelIntel.Security;

namespace oTelIntel.Tests.Data;

public sealed class VerificationRepositoryTests : IDisposable
{
    private readonly string _connectionString;
    private readonly SqliteConnection _keepAlive;
    private readonly ClusterRepository _clusterRepo;
    private readonly SqliteVerificationRepository _sut;

    public VerificationRepositoryTests()
    {
        _connectionString = $"Data Source=VerificationRepositoryTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
        DatabaseInitializer.Initialize(_connectionString);

        _clusterRepo = new ClusterRepository(
            new SqliteClusterMetadataRepository(_connectionString),
            new SqliteClusterSecretRepository(_connectionString, new DataProtectionSecretProtector(new EphemeralDataProtectionProvider())));
        _sut = new SqliteVerificationRepository(_connectionString, runsToKeepPerPair: 3);
    }

    public void Dispose() => _keepAlive.Dispose();

    private int InsertApplication(string name)
    {
        new SqliteApplicationRepository(_connectionString).Insert(new Application { Name = name });
        return _keepAlive.QuerySingle<int>("SELECT Id FROM Applications WHERE Name = @Name", new { Name = name });
    }

    private int InsertCluster(string name) => _clusterRepo.Insert(new Cluster { Name = name });

    [Fact]
    public void GetLatest_WithNoRuns_ReturnsNull()
    {
        _sut.GetLatest(InsertApplication("App"), InsertCluster("C")).Should().BeNull();
    }

    [Fact]
    public void GetLatest_ReturnsMostRecentRunForPair()
    {
        var app = InsertApplication("App");
        var cluster = InsertCluster("C");
        var t0 = new DateTime(2026, 10, 1, 9, 0, 0, DateTimeKind.Utc);
        _sut.InsertRun(app, cluster, t0, false);
        _sut.InsertRun(app, cluster, t0.AddMinutes(5), true);

        var latest = _sut.GetLatest(app, cluster);

        latest.Success.Should().BeTrue();
        latest.VerifiedAt.ToUniversalTime().Should().Be(t0.AddMinutes(5));
    }

    [Fact]
    public void GetLatest_IsScopedToThePair_NotTheCluster()
    {
        var appA = InsertApplication("AppA");
        var appB = InsertApplication("AppB");
        var cluster = InsertCluster("Shared");
        _sut.InsertRun(appA, cluster, DateTime.UtcNow.AddMinutes(-1), success: false);
        _sut.InsertRun(appB, cluster, DateTime.UtcNow, success: true);

        _sut.GetLatest(appA, cluster)!.Success.Should().BeFalse();
    }

    [Fact]
    public void Insert_BeyondRetention_PrunesOldestRunsForThatPairOnly()
    {
        var app = InsertApplication("App");
        var other = InsertApplication("Other");
        var cluster = InsertCluster("C");
        var t0 = DateTime.UtcNow.AddHours(-1);
        _sut.InsertRun(other, cluster, t0);
        for (var i = 0; i < 5; i++)
            _sut.Insert(app, cluster, new ClusterVerificationResult { ScanAt = t0.AddMinutes(i), ErrorMessage = $"run{i}" });

        _sut.CountRuns(app, cluster).Should().Be(3);
        _sut.CountRuns(other, cluster).Should().Be(1);
        _keepAlive.Query<string>(
                "SELECT ErrorMessage FROM Verifications WHERE ApplicationId = @App ORDER BY VerifiedAt",
                new { App = app })
            .Should().Equal("run2", "run3", "run4");
    }

    [Fact]
    public void DeletingCluster_RemovesItsVerificationsAndTheirDetails()
    {
        var app = InsertApplication("App");
        var cluster = InsertCluster("C");
        _sut.Insert(app, cluster, VerificationRuns.Full(DateTime.UtcNow));

        _clusterRepo.Delete(cluster);

        _sut.CountRuns(app, cluster).Should().Be(0);
        _keepAlive.ExecuteScalar<int>(
                "SELECT (SELECT COUNT(*) FROM VerificationServices) + (SELECT COUNT(*) FROM VerificationServiceIssues)" +
                "     + (SELECT COUNT(*) FROM VerificationCollectorItems)")
            .Should().Be(0);
    }

    [Fact]
    public void ClusterLastVerifiedAt_IsLatestRunAcrossApplications()
    {
        var appA = InsertApplication("AppA");
        var appB = InsertApplication("AppB");
        var cluster = InsertCluster("C");
        var latest = new DateTime(2026, 10, 2, 12, 0, 0, DateTimeKind.Utc);
        _sut.InsertRun(appA, cluster, latest.AddHours(-2));
        _sut.InsertRun(appB, cluster, latest);

        _clusterRepo.GetById(cluster)!.LastVerifiedAt!.Value.ToUniversalTime().Should().Be(latest);
    }

    [Fact]
    public void LinkedClusterLastVerifiedAt_IsScopedToTheApplication()
    {
        var appA = InsertApplication("AppA");
        var appB = InsertApplication("AppB");
        var cluster = InsertCluster("C");
        var links = new SqliteApplicationClusterRepository(_connectionString);
        links.Link(appA, cluster);
        links.Link(appB, cluster);
        var aRun = new DateTime(2026, 10, 2, 9, 0, 0, DateTimeKind.Utc);
        _sut.InsertRun(appA, cluster, aRun);
        _sut.InsertRun(appB, cluster, aRun.AddHours(1));

        links.GetClustersByApplicationId(appA).Single().LastVerifiedAt!.Value.ToUniversalTime().Should().Be(aRun);
    }
}
