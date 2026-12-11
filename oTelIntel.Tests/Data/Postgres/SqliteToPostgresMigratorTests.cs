using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Npgsql;
using oTelIntel.Common;
using oTelIntel.Data.Migration;
using oTelIntel.Data.Postgres;
using oTelIntel.Models;
using oTelIntel.Tests.Data.Contracts;

namespace oTelIntel.Tests.Data.Postgres;

/// <summary>Copies a real SQLite database into a fresh PostgreSQL database per test.</summary>
[Collection(PostgresCollection.Name)]
public sealed class SqliteToPostgresMigratorTests : IDisposable
{
    // Whole microseconds: timestamptz drops the 7th digit, which the store contracts already cover.
    private static readonly DateTime SummerUtc = new DateTime(2026, 7, 1, 12, 30, 15, DateTimeKind.Utc).AddTicks(1234560);

    private readonly PostgresFixture _fixture;
    private readonly SqliteStoreProvider _sqlite = new();

    public SqliteToPostgresMigratorTests(PostgresFixture fixture) => _fixture = fixture;

    public void Dispose() => _sqlite.Dispose();

    private Stores Source => _sqlite.Stores;

    private async Task<string> EmptyTargetAsync()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason);
        return await _fixture.CreateDatabaseAsync($"migrate_{Guid.NewGuid():N}", applySchema: true);
    }

    private Task<Result<MigrationReport>> MigrateAsync(string target) =>
        new SqliteToPostgresMigrator(_sqlite.ConnectionString).MigrateAsync(target, CancellationToken.None);

    private static Stores PostgresStores(string cs) => new(
        new PostgresApplicationRepository(cs), new PostgresRepoRepository(cs), new PostgresApplicationRepoRepository(cs),
        new PostgresServiceRepository(cs), new PostgresClusterMetadataRepository(cs),
        new PostgresApplicationClusterRepository(cs), new PostgresVerificationRepository(cs));

    private static async Task<int> TotalRowsAsync(string cs)
    {
        await using var connection = new NpgsqlConnection(cs);
        var total = 0;
        foreach (var table in PostgresConnectionTester.RequiredTables)
            total += await connection.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {table}");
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

        var cluster = Source.Clusters.Insert(new Cluster
        {
            Name = "prod", Namespace = "observability", CountConnectorPort = 9999, UseInClusterConfig = true
        });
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
        var copied = PostgresStores(target);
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
        // The run's own dates carry 7-digit ticks, so they are compared at timestamptz precision.
        latest.Result.Should().BeEquivalentTo(VerificationRuns.Full(SummerUtc), o => o.WithStrictOrdering()
            .Using<DateTime>(ctx => ctx.Subject.Should().BeCloseTo(ctx.Expectation, TimeSpan.FromMicroseconds(1)))
            .WhenTypeIs<DateTime>());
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
        // Without moving the sequences, every first insert below would collide with a copied id.
        var target = await EmptyTargetAsync();
        var (app, repo, cluster, run) = SeedSource();
        await MigrateAsync(target);
        var stores = PostgresStores(target);

        stores.Applications.Insert(new Application { Name = "new" });
        var newApp = stores.Applications.GetAll().Single(a => a.Name == "new").Id;
        var newRepo = stores.Repos.Insert(new Repo { Name = "new", Url = "https://example.com/new.git" });
        var newCluster = stores.Clusters.Insert(new Cluster { Name = "new" });
        var newRun = stores.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc.AddHours(1)));

        newApp.Should().BeGreaterThan(app);
        newRepo.Should().BeGreaterThan(repo);
        newCluster.Should().BeGreaterThan(cluster);
        newRun.Should().BeGreaterThan(run);
    }

    [SkippableFact]
    public async Task MigrateAsync_FromEmptySqlite_LeavesSequencesStartingAtOne()
    {
        var target = await EmptyTargetAsync();

        var result = await MigrateAsync(target);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        PostgresStores(target).Repos.Insert(new Repo { Name = "first", Url = "https://example.com/f.git" }).Should().Be(1);
    }

    [SkippableFact]
    public async Task MigrateAsync_WhenTargetHasData_RefusesAndWritesNothing()
    {
        var target = await EmptyTargetAsync();
        SeedSource();
        PostgresStores(target).Repos.Insert(new Repo { Name = "already", Url = "https://example.com/a.git" });

        var result = await MigrateAsync(target);

        result.Error!.Code.Should().Be(ErrorCode.Conflict);
        result.Error.Message.Should().Contain("repos");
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
    public async Task MigrateAsync_WhenARowIsRejected_CopiesNothingAndNamesTheProblem()
    {
        var target = await EmptyTargetAsync();
        var (_, repo, _, _) = SeedSource();
        // SQLite text can hold a NUL character; PostgreSQL text cannot.
        Source.Services.Insert(new Service { RepoId = repo, Name = "bad\0name" });

        var result = await MigrateAsync(target);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().StartWith("Nothing was copied").And.Contain("22021");
        (await TotalRowsAsync(target)).Should().Be(0);
    }

    [SkippableFact]
    public async Task MigrateAsync_DateWithoutZoneDesignator_IsTreatedAsUtc()
    {
        var target = await EmptyTargetAsync();
        var repo = Source.Repos.Insert(new Repo { Name = "legacy", Url = "https://example.com/l.git" });
        using (var c = new SqliteConnection(_sqlite.ConnectionString))
            c.Execute("UPDATE Repos SET LastAnalysedAt = '2026-07-01T12:30:15.123456' WHERE Id = @Id", new { Id = repo });

        await MigrateAsync(target);

        PostgresStores(target).Repos.GetById(repo)!.LastAnalysedAt!.Value.ToUniversalTime().Should().Be(SummerUtc);
    }

    [Theory]
    [InlineData("Applications", "applications")]
    [InlineData("VerificationServiceIssues", "verification_service_issues")]
    [InlineData("CollectorCountConnectorEndpointUnavailable", "collector_count_connector_endpoint_unavailable")]
    [InlineData("K8sServiceName", "k8s_service_name")]
    [InlineData("K8sOtelServiceName", "k8s_otel_service_name")]
    [InlineData("Id", "id")]
    public void SnakeCase_MapsSourceNamesToPostgresNames(string pascal, string snake)
    {
        SqliteToPostgresMigrator.SnakeCase(pascal).Should().Be(snake);
    }
}
