using Dapper;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using oTelIntel.Common;
using oTelIntel.Data.Migration;
using oTelIntel.Data.SqlServer;
using oTelIntel.Models;
using oTelIntel.Tests.Data.Contracts;

namespace oTelIntel.Tests.Data.SqlServer;

/// <summary>Copies a real SQLite database into a fresh SQL Server database per test.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class SqliteToSqlServerMigratorTests : IDisposable
{
    private static readonly DateTime SummerUtc = new DateTime(2026, 7, 1, 12, 30, 15, DateTimeKind.Utc).AddTicks(1234567);

    private readonly SqlServerFixture _fixture;
    private readonly SqliteStoreProvider _sqlite = new();

    public SqliteToSqlServerMigratorTests(SqlServerFixture fixture) => _fixture = fixture;

    public void Dispose() => _sqlite.Dispose();

    private Stores Source => _sqlite.Stores;

    private async Task<string> EmptyTargetAsync()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason);
        return await _fixture.CreateDatabaseAsync($"migrate_{Guid.NewGuid():N}", applySchema: true);
    }

    private Task<Result<MigrationReport>> MigrateAsync(string target) =>
        new SqliteToSqlServerMigrator(_sqlite.ConnectionString).MigrateAsync(target, CancellationToken.None);

    private static Stores SqlServerStores(string cs) => new(
        new SqlServerApplicationRepository(cs), new SqlServerRepoRepository(cs), new SqlServerApplicationRepoRepository(cs),
        new SqlServerServiceRepository(cs), new SqlServerClusterMetadataRepository(cs),
        new SqlServerApplicationClusterRepository(cs), new SqlServerVerificationRepository(cs));

    private static async Task<int> TotalRowsAsync(string cs)
    {
        await using var connection = new SqlConnection(cs);
        var total = 0;
        foreach (var table in SqlServerConnectionTester.RequiredTables)
            total += await connection.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM dbo.[{table}]");
        return total;
    }

    /// <summary>A small but complete dataset, with id gaps so preserved ids are distinguishable from renumbered ones.</summary>
    private (int App, int Repo, int Cluster, int Run) SeedSource()
    {
        Source.Applications.Insert(new Application { Name = "Deleted" });
        Source.Applications.Insert(new Application { Name = "Payments", Description = "Cards", IsActive = false });
        var deleted = Source.Applications.GetAll().Single(a => a.Name == "Deleted").Id;
        using (var c = new SqliteConnection(_sqlite.ConnectionString))
            c.Execute("DELETE FROM Applications WHERE Id = @Id", new { Id = deleted });
        var app = Source.Applications.GetAll().Single().Id;

        var repo = Source.Repos.Insert(new Repo { Name = "checkout", Url = "https://example.com/checkout.git", SourcePath = "src" });
        Source.Repos.SetLastAnalysedAt(repo, SummerUtc);
        Source.ApplicationRepos.Link(app, repo);
        Source.Services.Insert(new Service
        {
            RepoId = repo, Name = "api", Path = "src/api", Language = "C#", OtelServiceName = "checkout-api",
            HasTraces = true, HasLogs = true, Include = false
        });

        var cluster = Source.Clusters.Insert(new Cluster { Name = "prod", Namespace = "observability", CountConnectorPort = 9999 });
        Source.ApplicationClusters.Link(app, cluster);
        Source.Verifications.InsertRun(app, cluster, SummerUtc.AddHours(-1));
        var run = Source.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));
        return (app, repo, cluster, run);
    }

    [SkippableFact]
    public async Task MigrateAsync_CopiesEveryTable_PreservingIdsAndValues()
    {
        var target = await EmptyTargetAsync();
        var (app, repo, cluster, run) = SeedSource();

        var result = await MigrateAsync(target);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        var copied = SqlServerStores(target);
        copied.Applications.GetAll().Should().BeEquivalentTo(Source.Applications.GetAll());
        copied.Repos.GetById(repo)!.LastAnalysedAt!.Value.ToUniversalTime().Should().Be(SummerUtc);
        copied.Repos.GetById(repo)!.SourcePath.Should().Be("src");
        copied.ApplicationRepos.GetReposByApplicationId(app).Select(r => r.Id).Should().Equal(repo);
        copied.Services.GetByRepoId(repo).Should().BeEquivalentTo(Source.Services.GetByRepoId(repo));
        copied.Clusters.GetById(cluster).Should().BeEquivalentTo(Source.Clusters.GetById(cluster),
            o => o.Excluding(c => c.LastVerifiedAt));
        copied.ApplicationClusters.IsLinked(app, cluster).Should().BeTrue();
        copied.Verifications.CountRuns(app, cluster).Should().Be(2);

        var latest = copied.Verifications.GetLatest(app, cluster)!;
        latest.Id.Should().Be(run);
        latest.VerifiedAt.ToUniversalTime().Should().Be(SummerUtc);
        latest.Result.Should().BeEquivalentTo(VerificationRuns.Full(SummerUtc), o => o.WithStrictOrdering());
    }

    [SkippableFact]
    public async Task MigrateAsync_ReportsRowCountsPerTable()
    {
        var target = await EmptyTargetAsync();
        SeedSource();

        var report = (await MigrateAsync(target)).Value!;

        report.Tables.ToDictionary(t => t.Table, t => t.Copied).Should().Equal(new Dictionary<string, int>
        {
            ["Applications"] = 1, ["Repos"] = 1, ["ApplicationRepos"] = 1, ["Services"] = 1,
            ["Clusters"] = 1, ["ApplicationClusters"] = 1, ["Verifications"] = 2,
            ["VerificationServices"] = 3, ["VerificationServiceIssues"] = 3, ["VerificationCollectorItems"] = 5
        });
    }

    [SkippableFact]
    public async Task MigrateAsync_NewRowsAfterwardsGetIdsAboveTheCopiedOnes()
    {
        var target = await EmptyTargetAsync();
        var (_, repo, _, _) = SeedSource();
        await MigrateAsync(target);

        var next = SqlServerStores(target).Repos.Insert(new Repo { Name = "new", Url = "https://example.com/new.git" });

        next.Should().BeGreaterThan(repo);
    }

    [SkippableFact]
    public async Task MigrateAsync_WhenTargetHasData_RefusesAndWritesNothing()
    {
        var target = await EmptyTargetAsync();
        SeedSource();
        SqlServerStores(target).Repos.Insert(new Repo { Name = "already", Url = "https://example.com/a.git" });

        var result = await MigrateAsync(target);

        result.Error!.Code.Should().Be(ErrorCode.Conflict);
        result.Error.Message.Should().Contain("Repos");
        (await TotalRowsAsync(target)).Should().Be(1);
    }

    [SkippableFact]
    public async Task MigrateAsync_RunTwice_SecondRunIsRefused()
    {
        var target = await EmptyTargetAsync();
        SeedSource();
        await MigrateAsync(target);
        var rowsAfterFirst = await TotalRowsAsync(target);

        var second = await MigrateAsync(target);

        second.Error!.Code.Should().Be(ErrorCode.Conflict);
        (await TotalRowsAsync(target)).Should().Be(rowsAfterFirst);
    }

    [SkippableFact]
    public async Task MigrateAsync_SkipsOrphanRowsAndReportsThem()
    {
        var target = await EmptyTargetAsync();
        SeedSource();
        using (var c = new SqliteConnection(_sqlite.ConnectionString))
        {
            c.Open();
            // Simulates rows left behind by an older build that did not enforce foreign keys.
            c.Execute("PRAGMA foreign_keys = OFF; INSERT INTO Services (RepoId, Name) VALUES (9999, 'orphan')");
        }

        var report = (await MigrateAsync(target)).Value!;

        report.Tables.Single(t => t.Table == "Services").Should().Be(new TableCopy("Services", Copied: 1, Skipped: 1));
    }

    [SkippableFact]
    public async Task MigrateAsync_SkipsDetailsOfOrphanRuns()
    {
        var target = await EmptyTargetAsync();
        var (app, _, _, _) = SeedSource();
        var gone = Source.Clusters.Insert(new Cluster { Name = "gone" });
        Source.Verifications.Insert(app, gone, VerificationRuns.Full(SummerUtc));
        using (var c = new SqliteConnection(_sqlite.ConnectionString))
        {
            c.Open();
            // An older build that did not enforce foreign keys could leave the run behind.
            c.Execute("PRAGMA foreign_keys = OFF; DELETE FROM Clusters WHERE Id = @Id", new { Id = gone });
        }

        var result = await MigrateAsync(target);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.Tables.Where(t => t.Table.StartsWith("Verification")).Select(t => (t.Table, t.Copied, t.Skipped))
            .Should().Equal(("Verifications", 2, 1), ("VerificationServices", 3, 3),
                ("VerificationServiceIssues", 3, 3), ("VerificationCollectorItems", 5, 5));
    }

    [SkippableFact]
    public async Task MigrateAsync_WhenAValueDoesNotFit_CopiesNothingAndNamesTheProblem()
    {
        var target = await EmptyTargetAsync();
        var (_, repo, _, _) = SeedSource();
        // SQLite has no length limit on Language. SQL Server's column is nvarchar(100).
        Source.Services.Insert(new Service { RepoId = repo, Name = "too-long", Language = new string('x', 101) });

        var result = await MigrateAsync(target);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().StartWith("Nothing was copied").And.Contain("Language");
        (await TotalRowsAsync(target)).Should().Be(0);
    }

    [SkippableFact]
    public async Task MigrateAsync_DateWithoutZoneDesignator_IsTreatedAsUtc()
    {
        var target = await EmptyTargetAsync();
        var repo = Source.Repos.Insert(new Repo { Name = "legacy", Url = "https://example.com/l.git" });
        using (var c = new SqliteConnection(_sqlite.ConnectionString))
            c.Execute("UPDATE Repos SET LastAnalysedAt = '2026-07-01T12:30:15.1234567' WHERE Id = @Id", new { Id = repo });

        await MigrateAsync(target);

        SqlServerStores(target).Repos.GetById(repo)!.LastAnalysedAt!.Value.ToUniversalTime().Should().Be(SummerUtc);
    }
}
