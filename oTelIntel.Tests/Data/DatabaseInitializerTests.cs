using System.Text.Json;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;

namespace oTelIntel.Tests.Data;

public class DatabaseInitializerTests
{
    private static string UniqueConnectionString() =>
        $"Data Source=file:test_{Guid.NewGuid():N}?mode=memory&cache=shared";

    [Fact]
    public void Initialize_OnFreshDatabase_CreatesAllExpectedTables()
    {
        var cs = UniqueConnectionString();
        // Opened first: the shared in-memory database only exists while a connection holds it, and
        // other test classes call SqliteConnection.ClearAllPools() in parallel.
        using var connection = new SqliteConnection(cs);
        connection.Open();

        DatabaseInitializer.Initialize(cs);
        var tables = connection
            .Query<string>("SELECT name FROM sqlite_master WHERE type='table' ORDER BY name")
            .ToList();

        tables.Should().Contain(["ApplicationClusters", "ApplicationRepos", "Applications", "Clusters", "ClusterSecrets", "Repos", "Services"]);
    }

    [Fact]
    public void Initialize_OnFreshDatabase_ReposTableHasNoApplicationIdColumn()
    {
        var cs = UniqueConnectionString();
        // Opened first: the shared in-memory database only exists while a connection holds it, and
        // other test classes call SqliteConnection.ClearAllPools() in parallel.
        using var connection = new SqliteConnection(cs);
        connection.Open();

        DatabaseInitializer.Initialize(cs);
        var columns = connection
            .Query<dynamic>("PRAGMA table_info(Repos)")
            .Select(c => (string)c.name)
            .ToList();

        columns.Should().NotContain("ApplicationId");
        columns.Should().Contain(["Id", "Name", "Url", "LastAnalysedAt"]);
    }

    [Fact]
    public void Initialize_OnFreshDatabase_ClustersTableHasNewAuthColumns()
    {
        var cs = UniqueConnectionString();
        // Opened first: the shared in-memory database only exists while a connection holds it, and
        // other test classes call SqliteConnection.ClearAllPools() in parallel.
        using var connection = new SqliteConnection(cs);
        connection.Open();

        DatabaseInitializer.Initialize(cs);
        var columns = connection
            .Query<dynamic>("PRAGMA table_info(Clusters)")
            .Select(c => (string)c.name)
            .ToList();

        columns.Should().Contain(["UseInClusterConfig", "KubeConfigContent"]);
        columns.Should().NotContain("KubeConfigPath");
    }

    [Fact]
    public void Initialize_OnFreshDatabase_ClustersTableHasNoZPagesPortColumn()
    {
        var cs = UniqueConnectionString();
        // Opened first: the shared in-memory database only exists while a connection holds it, and
        // other test classes call SqliteConnection.ClearAllPools() in parallel.
        using var connection = new SqliteConnection(cs);
        connection.Open();

        DatabaseInitializer.Initialize(cs);
        ClusterColumns(connection).Should().NotContain("ZPagesPort");
    }

    [Fact]
    public void Initialize_OnDatabaseWithLegacyZPagesPortColumn_DropsColumnAndKeepsRows()
    {
        var cs = UniqueConnectionString();
        // Held open so the shared in-memory database outlives Initialize's own connection.
        using var connection = new SqliteConnection(cs);
        connection.Open();
        connection.Execute(LegacyClustersTable + "INSERT INTO Clusters (Name, ZPagesPort) VALUES ('legacy', 55680);");

        DatabaseInitializer.Initialize(cs);

        ClusterColumns(connection).Should().NotContain("ZPagesPort");
        connection.Query<string>("SELECT Name FROM Clusters").Should().Equal("legacy");
    }

    [Fact]
    public void Initialize_OnLegacyDatabase_MovesResultOfSingleLinkedClusterToVerifications()
    {
        using var connection = LegacyDatabaseWithResults(out var cs);

        DatabaseInitializer.Initialize(cs);

        connection.Query<(long ApplicationId, long ClusterId, string VerifiedAt, long Success)>(
                "SELECT ApplicationId, ClusterId, VerifiedAt, Success FROM Verifications")
            .Should().Equal((1L, 1L, "2026-10-01T09:00:00.0000000Z", 1L));
    }

    [Fact]
    public void Initialize_OnLegacyDatabase_DropsClusterVerificationColumns()
    {
        using var connection = LegacyDatabaseWithResults(out var cs);

        DatabaseInitializer.Initialize(cs);

        ClusterColumns(connection).Should().NotContain(["LastVerifiedAt", "LastVerificationResultJson"]);
        connection.Query<string>("SELECT Name FROM Clusters ORDER BY Id").Should().Equal("single", "shared");
    }

    [Fact]
    public void Initialize_OnFreshDatabase_ClustersTableHasNoLogScanColumns()
    {
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();

        DatabaseInitializer.Initialize(cs);

        ClusterColumns(connection).Should().NotContain(["LogScanWindowSeconds", "LogScanTailLines"]);
    }

    [Fact]
    public void Initialize_OnLegacyDatabase_DropsLogScanColumnsAndKeepsRows()
    {
        using var connection = LegacyDatabaseWithResults(out var cs);

        DatabaseInitializer.Initialize(cs);

        ClusterColumns(connection).Should().NotContain(["LogScanWindowSeconds", "LogScanTailLines"]);
        connection.ExecuteScalar<long>("SELECT COUNT(*) FROM Clusters").Should().Be(2);
    }

    [Fact]
    public void Initialize_RunTwiceOnLegacyDatabase_DoesNotDuplicateMigratedRuns()
    {
        using var connection = LegacyDatabaseWithResults(out var cs);

        DatabaseInitializer.Initialize(cs);
        DatabaseInitializer.Initialize(cs);

        connection.ExecuteScalar<long>("SELECT COUNT(*) FROM Verifications").Should().Be(1);
    }

    // ── Verifications.ResultJson → columns and detail tables ──

    private static readonly DateTime ScanAt = new DateTime(2026, 7, 1, 12, 30, 15, DateTimeKind.Utc).AddTicks(1234567);

    /// <summary>
    /// A database from before the detail tables: run 1 holds a full result as the app serialised
    /// it, run 2 holds JSON that cannot be read. Foreign keys are off only on this seeding
    /// connection, so the runs can exist without application and cluster rows.
    /// </summary>
    private static SqliteConnection DatabaseWithResultJson(out string cs)
    {
        cs = UniqueConnectionString();
        var connection = new SqliteConnection(cs);
        connection.Open();
        connection.Execute(
            """
            PRAGMA foreign_keys = OFF;
            CREATE TABLE Verifications (
                Id            INTEGER PRIMARY KEY AUTOINCREMENT,
                ApplicationId INTEGER NOT NULL REFERENCES Applications(Id) ON DELETE CASCADE,
                ClusterId     INTEGER NOT NULL REFERENCES Clusters(Id)     ON DELETE CASCADE,
                VerifiedAt    TEXT    NOT NULL,
                Success       INTEGER NOT NULL,
                ResultJson    TEXT    NOT NULL
            );
            INSERT INTO Verifications (ApplicationId, ClusterId, VerifiedAt, Success, ResultJson)
            VALUES (1, 1, @VerifiedAt, 0, @Full),
                   (1, 2, @VerifiedAt, 1, 'not json');
            """,
            new { VerifiedAt = ScanAt.ToString("o"), Full = JsonSerializer.Serialize(VerificationRuns.Full(ScanAt)) });
        return connection;
    }

    private static int DetailRows(SqliteConnection connection) => connection.ExecuteScalar<int>(
        "SELECT (SELECT COUNT(*) FROM VerificationServices) + (SELECT COUNT(*) FROM VerificationServiceIssues)" +
        "     + (SELECT COUNT(*) FROM VerificationCollectorItems)");

    [Fact]
    public void Initialize_OnFreshDatabase_CreatesVerificationDetailTables_AndNoResultJson()
    {
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();

        DatabaseInitializer.Initialize(cs);

        TableExists(connection, "VerificationServices").Should().BeTrue();
        TableExists(connection, "VerificationServiceIssues").Should().BeTrue();
        TableExists(connection, "VerificationCollectorItems").Should().BeTrue();
        Columns(connection, "Verifications").Should().NotContain("ResultJson");
    }

    [Fact]
    public void Initialize_OnDatabaseWithResultJson_MovesEveryDetailIntoTables()
    {
        using var connection = DatabaseWithResultJson(out var cs);

        DatabaseInitializer.Initialize(cs);

        new SqliteVerificationRepository(cs).GetLatest(1, 1)!.Result
            .Should().BeEquivalentTo(VerificationRuns.Full(ScanAt), o => o.WithStrictOrdering());
    }

    [Fact]
    public void Initialize_OnDatabaseWithResultJson_KeepsRunWithUnreadableJson_WithoutDetails()
    {
        using var connection = DatabaseWithResultJson(out var cs);

        DatabaseInitializer.Initialize(cs);

        var unreadable = new SqliteVerificationRepository(cs).GetLatest(1, 2)!;
        unreadable.Success.Should().BeTrue();
        unreadable.Result.Services.Should().BeEmpty();
    }

    [Fact]
    public void Initialize_OnDatabaseWithResultJson_DropsResultJson()
    {
        using var connection = DatabaseWithResultJson(out var cs);

        DatabaseInitializer.Initialize(cs);

        Columns(connection, "Verifications").Should().NotContain("ResultJson");
    }

    [Fact]
    public void Initialize_RunTwiceOnDatabaseWithResultJson_DoesNotDuplicateDetails()
    {
        using var connection = DatabaseWithResultJson(out var cs);
        DatabaseInitializer.Initialize(cs);
        var once = DetailRows(connection);

        DatabaseInitializer.Initialize(cs);

        once.Should().Be(11);
        DetailRows(connection).Should().Be(once);
    }

    [Fact]
    public void Initialize_SecondStart_KeepsReportingViews_AndDropsStagingColumn()
    {
        // Every start re-adds and drops the ResultJson staging column, with the view already in place.
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        DatabaseInitializer.Initialize(cs);

        DatabaseInitializer.Initialize(cs);

        Columns(connection, "Verifications").Should().NotContain("ResultJson");
        connection.ExecuteScalar<long>("SELECT COUNT(*) FROM LatestVerifications").Should().Be(0);
        connection.ExecuteScalar<long>("SELECT COUNT(*) FROM LatestVerificationServices").Should().Be(0);
    }

    // ── Retired ExportSettings → StorageSettings ──

    private static SqliteConnection DatabaseWithExportSettings(out string cs)
    {
        cs = UniqueConnectionString();
        var connection = new SqliteConnection(cs);
        connection.Open();
        connection.Execute(
            """
            CREATE TABLE ExportSettings (Id INTEGER PRIMARY KEY CHECK (Id = 1), Enabled INTEGER NOT NULL DEFAULT 0, ConnectionString TEXT);
            INSERT INTO ExportSettings (Id, Enabled, ConnectionString) VALUES (1, 1, 'ciphertext-cs');
            """);
        return connection;
    }

    private static bool TableExists(SqliteConnection connection, string table) =>
        connection.ExecuteScalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@T", new { T = table }) > 0;

    [Fact]
    public void Initialize_CarriesExportConnectionStringIntoStorageSettings_AndDropsExportSettings()
    {
        using var connection = DatabaseWithExportSettings(out var cs);

        DatabaseInitializer.Initialize(cs);

        connection.QuerySingle<(string, string)>("SELECT Provider, SqlServerConnectionString FROM StorageSettings")
            .Should().Be(("Sqlite", "ciphertext-cs"));
        TableExists(connection, "ExportSettings").Should().BeFalse();
    }

    [Fact]
    public void Initialize_WhenStorageSettingsAlreadyExist_DoesNotOverwriteThem()
    {
        using var connection = DatabaseWithExportSettings(out var cs);
        connection.Execute(
            """
            CREATE TABLE StorageSettings (Id INTEGER PRIMARY KEY CHECK (Id = 1), Provider TEXT NOT NULL DEFAULT 'Sqlite', SqlServerConnectionString TEXT);
            INSERT INTO StorageSettings VALUES (1, 'SqlServer', 'newer-cs');
            """);

        DatabaseInitializer.Initialize(cs);

        connection.QuerySingle<(string, string)>("SELECT Provider, SqlServerConnectionString FROM StorageSettings")
            .Should().Be(("SqlServer", "newer-cs"));
    }

    [Fact]
    public void Initialize_OnFreshDatabase_HasStorageSettingsAndNoExportSettings()
    {
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();

        DatabaseInitializer.Initialize(cs);

        TableExists(connection, "StorageSettings").Should().BeTrue();
        TableExists(connection, "ExportSettings").Should().BeFalse();
    }

    // ── StorageSettings → StorageConfig (widened provider CHECK) ──

    private static (string Provider, string? ConnectionString) StorageConfigRow(SqliteConnection connection) =>
        connection.QuerySingle<(string, string?)>("SELECT Provider, ConnectionString FROM StorageConfig");

    private static SqliteConnection DatabaseWithStorageSettings(out string cs, string provider, string? connectionString)
    {
        cs = UniqueConnectionString();
        var connection = new SqliteConnection(cs);
        connection.Open();
        connection.Execute(
            """
            CREATE TABLE StorageSettings (Id INTEGER PRIMARY KEY CHECK (Id = 1), Provider TEXT NOT NULL DEFAULT 'Sqlite' CHECK (Provider IN ('Sqlite', 'SqlServer')), SqlServerConnectionString TEXT);
            INSERT INTO StorageSettings VALUES (1, @Provider, @ConnectionString);
            """,
            new { Provider = provider, ConnectionString = connectionString });
        return connection;
    }

    [Fact]
    public void Initialize_CopiesStorageSettingsIntoStorageConfig_AndKeepsTheOldTable()
    {
        using var connection = DatabaseWithStorageSettings(out var cs, "SqlServer", "ciphertext-cs");

        DatabaseInitializer.Initialize(cs);

        StorageConfigRow(connection).Should().Be(("SqlServer", "ciphertext-cs"));
        connection.QuerySingle<(string, string)>("SELECT Provider, SqlServerConnectionString FROM StorageSettings")
            .Should().Be(("SqlServer", "ciphertext-cs"));
    }

    [Fact]
    public void Initialize_WhenStorageConfigAlreadyExists_DoesNotOverwriteIt()
    {
        using var connection = DatabaseWithStorageSettings(out var cs, "SqlServer", "old-cs");
        DatabaseInitializer.Initialize(cs);
        connection.Execute("UPDATE StorageConfig SET Provider = 'Postgres', ConnectionString = 'newer-cs'");

        DatabaseInitializer.Initialize(cs);

        StorageConfigRow(connection).Should().Be(("Postgres", "newer-cs"));
    }

    [Fact]
    public void Initialize_CarriesExportConnectionStringAllTheWayIntoStorageConfig()
    {
        using var connection = DatabaseWithExportSettings(out var cs);

        DatabaseInitializer.Initialize(cs);

        StorageConfigRow(connection).Should().Be(("Sqlite", "ciphertext-cs"));
    }

    [Fact]
    public void Initialize_OnFreshDatabase_HasEmptyStorageConfigThatAcceptsPostgres()
    {
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();

        DatabaseInitializer.Initialize(cs);

        connection.ExecuteScalar<long>("SELECT COUNT(*) FROM StorageConfig").Should().Be(0);
        var act = () => connection.Execute("INSERT INTO StorageConfig (Id, Provider) VALUES (1, 'Postgres')");
        act.Should().NotThrow();
    }

    // ── StorageConfig.ConnectionProvider ──

    private static string? ConnectionProviderOf(SqliteConnection connection) =>
        connection.QuerySingle<string?>("SELECT ConnectionProvider FROM StorageConfig");

    [Fact]
    public void Initialize_CopiedFromStorageSettings_MarksTheConnectionStringAsSqlServer()
    {
        using var connection = DatabaseWithStorageSettings(out var cs, "Sqlite", "ciphertext-cs");

        DatabaseInitializer.Initialize(cs);

        ConnectionProviderOf(connection).Should().Be("SqlServer");
    }

    [Fact]
    public void Initialize_StorageConfigWithoutTheColumn_AddsItAndMarksSavedStringAsSqlServer()
    {
        // StorageConfig as the step-1 build created it, before ConnectionProvider existed.
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        connection.Execute(
            """
            CREATE TABLE StorageConfig (Id INTEGER PRIMARY KEY CHECK (Id = 1), Provider TEXT NOT NULL DEFAULT 'Sqlite' CHECK (Provider IN ('Sqlite', 'SqlServer', 'Postgres')), ConnectionString TEXT);
            INSERT INTO StorageConfig VALUES (1, 'SqlServer', 'ciphertext-cs');
            """);

        DatabaseInitializer.Initialize(cs);

        ConnectionProviderOf(connection).Should().Be("SqlServer");
        StorageConfigRow(connection).Should().Be(("SqlServer", "ciphertext-cs"));
    }

    [Fact]
    public void Initialize_WithoutConnectionString_LeavesConnectionProviderEmpty()
    {
        using var connection = DatabaseWithStorageSettings(out var cs, "Sqlite", null);

        DatabaseInitializer.Initialize(cs);

        ConnectionProviderOf(connection).Should().BeNull();
    }

    [Fact]
    public void Initialize_Again_DoesNotOverwriteAPostgresConnectionProvider()
    {
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        DatabaseInitializer.Initialize(cs);
        connection.Execute("INSERT INTO StorageConfig (Id, ConnectionString, ConnectionProvider) VALUES (1, 'pg-cs', 'Postgres')");

        DatabaseInitializer.Initialize(cs);

        ConnectionProviderOf(connection).Should().Be("Postgres");
    }

    [Fact]
    public void StorageConfig_RejectsSqliteAsConnectionProvider()
    {
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        DatabaseInitializer.Initialize(cs);

        var act = () => connection.Execute("INSERT INTO StorageConfig (Id, ConnectionProvider) VALUES (1, 'Sqlite')");

        act.Should().Throw<SqliteException>();
    }

    // ── Kubeconfig move: Clusters.KubeConfigContent → ClusterSecrets ──

    private static SqliteConnection LegacyDatabaseWithKubeConfigs(out string cs)
    {
        cs = UniqueConnectionString();
        var connection = new SqliteConnection(cs);
        connection.Open();
        connection.Execute(
            LegacyClustersTable +
            """
            INSERT INTO Clusters (Name, UseInClusterConfig, KubeConfigContent)
            VALUES ('with-config', 0, 'ciphertext-1'),
                   ('in-cluster',  1, NULL);
            """);
        return connection;
    }

    private static List<(long ClusterId, string Content)> Secrets(SqliteConnection connection) =>
        connection.Query<(long, string)>("SELECT ClusterId, KubeConfigContent FROM ClusterSecrets ORDER BY ClusterId").ToList();

    [Fact]
    public void Initialize_OnLegacyDatabase_MovesKubeConfigToClusterSecretsAndClearsColumn()
    {
        using var connection = LegacyDatabaseWithKubeConfigs(out var cs);

        DatabaseInitializer.Initialize(cs);

        Secrets(connection).Should().Equal((1L, "ciphertext-1"));
        connection.Query<string?>("SELECT KubeConfigContent FROM Clusters").Should().OnlyContain(c => c == null);
    }

    [Fact]
    public void Initialize_RunTwiceOnLegacyDatabase_KeepsOneSecretPerCluster()
    {
        using var connection = LegacyDatabaseWithKubeConfigs(out var cs);

        DatabaseInitializer.Initialize(cs);
        DatabaseInitializer.Initialize(cs);

        Secrets(connection).Should().Equal((1L, "ciphertext-1"));
    }

    [Fact]
    public void Initialize_WhenColumnHoldsNewerValue_OverwritesStaleSecret()
    {
        // An older build writes only the column, so a value there is newer than the stored secret.
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        DatabaseInitializer.Initialize(cs);
        connection.Execute(
            """
            INSERT INTO Clusters (Name, KubeConfigContent) VALUES ('c', 'newer');
            INSERT INTO ClusterSecrets (ClusterId, KubeConfigContent) VALUES (1, 'stale');
            """);

        DatabaseInitializer.Initialize(cs);

        Secrets(connection).Should().Equal((1L, "newer"));
        connection.ExecuteScalar<string?>("SELECT KubeConfigContent FROM Clusters").Should().BeNull();
    }

    /// <summary>
    /// Pre-Verifications database: cluster 1 is linked to one application (its result can be
    /// attributed), cluster 2 to two applications (it can't, so it must be discarded).
    /// </summary>
    private static SqliteConnection LegacyDatabaseWithResults(out string cs)
    {
        cs = UniqueConnectionString();
        var connection = new SqliteConnection(cs);
        connection.Open();
        connection.Execute(
            LegacyClustersTable +
            """
            CREATE TABLE Applications (
                Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                Name        TEXT    NOT NULL,
                Description TEXT    NOT NULL DEFAULT '',
                IsActive    INTEGER NOT NULL DEFAULT 1
            );
            CREATE TABLE ApplicationClusters (
                ApplicationId INTEGER NOT NULL REFERENCES Applications(Id) ON DELETE CASCADE,
                ClusterId     INTEGER NOT NULL REFERENCES Clusters(Id)     ON DELETE CASCADE,
                PRIMARY KEY (ApplicationId, ClusterId)
            );
            INSERT INTO Applications (Name) VALUES ('AppA'), ('AppB');
            INSERT INTO Clusters (Name, LastVerifiedAt, LastVerificationResultJson)
            VALUES ('single', '2026-10-01T09:00:00.0000000Z', '{"Success":true,"Services":[],"Collector":{}}'),
                   ('shared', '2026-10-01T10:00:00.0000000Z', '{"Success":false,"Services":[],"Collector":{}}');
            INSERT INTO ApplicationClusters (ApplicationId, ClusterId) VALUES (1, 1), (1, 2), (2, 2);
            """);
        return connection;
    }

    private const string LegacyClustersTable =
        """
        CREATE TABLE Clusters (
            Id                               INTEGER PRIMARY KEY AUTOINCREMENT,
            Name                             TEXT    NOT NULL,
            UseInClusterConfig               INTEGER NOT NULL DEFAULT 0,
            KubeConfigContent                TEXT,
            Namespace                        TEXT    NOT NULL DEFAULT 'default',
            CollectorServiceName             TEXT    NOT NULL DEFAULT 'opentelemetry-collector',
            ZPagesPort                       INTEGER NOT NULL DEFAULT 55679,
            CountConnectorPort               INTEGER NOT NULL DEFAULT 8889,
            CountConnectorScrapeAttempts     INTEGER NOT NULL DEFAULT 3,
            CountConnectorScrapeDelaySeconds INTEGER NOT NULL DEFAULT 5,
            LastVerifiedAt                   TEXT,
            LastVerificationResultJson       TEXT,
            LogScanWindowSeconds             INTEGER NOT NULL DEFAULT 300,
            LogScanTailLines                 INTEGER NOT NULL DEFAULT 500
        );

        """;

    private static List<string> ClusterColumns(SqliteConnection connection) => Columns(connection, "Clusters");

    private static List<string> Columns(SqliteConnection connection, string table) =>
        connection.Query<dynamic>($"PRAGMA table_info({table})").Select(c => (string)c.name).ToList();

    [Fact]
    public void Initialize_OnFreshDatabase_VerificationServicesHasCountColumns()
    {
        var cs = UniqueConnectionString();
        DatabaseInitializer.Initialize(cs);

        using var connection = new SqliteConnection(cs);
        connection.Open();

        Columns(connection, "VerificationServices").Should().Contain(["TracesCount", "MetricsCount", "LogsCount"]);
    }

    [Fact]
    public void Initialize_OnVerificationServicesWithoutCounts_AddsColumnsAndKeepsRowsAsNull()
    {
        // VerificationServices as built before the Count columns existed.
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        connection.Execute(
            """
            CREATE TABLE VerificationServices (
                Id                     INTEGER PRIMARY KEY AUTOINCREMENT,
                VerificationId         INTEGER NOT NULL,
                Seq                    INTEGER NOT NULL,
                ServiceName            TEXT    NOT NULL,
                OtelServiceName        TEXT,
                HasTraces              INTEGER NOT NULL,
                HasMetrics             INTEGER NOT NULL,
                HasLogs                INTEGER NOT NULL,
                FoundInCluster         INTEGER NOT NULL,
                K8sServiceName         TEXT,
                OtelEndpoint           TEXT,
                K8sOtelServiceName     TEXT,
                OtelEndpointConfigured INTEGER NOT NULL,
                EmittingTraces         INTEGER,
                EmittingMetrics        INTEGER,
                EmittingLogs           INTEGER,
                TracesConfirmedAt      TEXT,
                MetricsConfirmedAt     TEXT,
                LogsConfirmedAt        TEXT,
                UNIQUE (VerificationId, Seq)
            );
            INSERT INTO VerificationServices (VerificationId, Seq, ServiceName, HasTraces, HasMetrics, HasLogs,
                                              FoundInCluster, OtelEndpointConfigured, EmittingTraces)
            VALUES (1, 0, 'cart', 1, 0, 0, 1, 1, 1);
            """);

        DatabaseInitializer.Initialize(cs);

        connection.QuerySingle<(string, long?, long?, long?)>(
                "SELECT ServiceName, TracesCount, MetricsCount, LogsCount FROM VerificationServices")
            .Should().Be(("cart", (long?)null, (long?)null, (long?)null));
    }

    [Fact]
    public void ApplyMigrations_OnUpToDateDatabase_ReportsNoUnexpectedFailures()
    {
        // Every migration on a database that already has the current schema must either succeed or
        // fail as "already applied". Anything else would print a startup warning on every run.
        var cs = UniqueConnectionString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        DatabaseInitializer.Initialize(cs);

        var failures = DatabaseInitializer.ApplyMigrations(connection, DatabaseInitializer.LoadSchema().Migrations);

        failures.Should().BeEmpty();
    }

    [Fact]
    public void ApplyMigrations_ReportsUnexpectedFailureAndKeepsGoing()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var failures = DatabaseInitializer.ApplyMigrations(connection,
            "CREATE TABLE T (Id INTEGER); NOT VALID SQL; CREATE TABLE U (Id INTEGER);");

        failures.Should().ContainSingle().Which.Should().Contain("syntax error");
        connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'")
            .Should().Contain(["T", "U"]);
    }

    [Theory]
    [InlineData("ALTER TABLE T ADD COLUMN Id INTEGER")]           // duplicate column name
    [InlineData("ALTER TABLE T DROP COLUMN Missing")]             // no such column
    [InlineData("SELECT Missing FROM T")]                         // no such column
    [InlineData("DROP TABLE Missing")]                            // no such table
    [InlineData("INSERT INTO T (Id) SELECT Id FROM Missing")]     // no such table
    public void IsAlreadyApplied_ForChangeAlreadyInPlace_ReturnsTrue(string statement)
    {
        var ex = ErrorFrom(statement);

        DatabaseInitializer.IsAlreadyApplied(ex).Should().BeTrue();
    }

    [Theory]
    [InlineData("NOT VALID SQL")]                                 // syntax error
    [InlineData("INSERT INTO T (Id) VALUES (NULL)")]              // NOT NULL constraint
    [InlineData("CREATE TABLE T (Id INTEGER)")]                   // table already exists
    public void IsAlreadyApplied_ForRealFailure_ReturnsFalse(string statement)
    {
        var ex = ErrorFrom(statement);

        DatabaseInitializer.IsAlreadyApplied(ex).Should().BeFalse();
    }

    private static SqliteException ErrorFrom(string statement)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        connection.Execute("CREATE TABLE T (Id INTEGER NOT NULL)");

        var act = () => connection.Execute(statement);

        return act.Should().Throw<SqliteException>().Which;
    }

    [Fact]
    public void Initialize_IsIdempotent_DoesNotThrowOnSecondCall()
    {
        var cs = UniqueConnectionString();
        DatabaseInitializer.Initialize(cs);

        var act = () => DatabaseInitializer.Initialize(cs);

        act.Should().NotThrow();
    }
}
