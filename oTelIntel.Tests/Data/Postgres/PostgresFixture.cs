using Dapper;
using DotNet.Testcontainers.Builders;
using Npgsql;
using Testcontainers.PostgreSql;

namespace oTelIntel.Tests.Data.Postgres;

/// <summary>
/// One throwaway PostgreSQL container for the whole test run, with the db/postgres scripts applied
/// in order. When Docker is not available the fixture records why and the Postgres tests skip, so
/// the suite still passes on machines without Docker.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // Pinned to an exact current release. The Testcontainers.PostgreSql 4.16.0 default (15.1) is
    // years out of date.
    private const string Image = "postgres:17.12-alpine";
    private const string DatabaseName = "otelintel_tests";

    // Built in InitializeAsync, not here: Build() already checks Docker is reachable and throws.
    private PostgreSqlContainer? _container;

    /// <summary>Why the Postgres tests are skipped, or null when Postgres is available.</summary>
    public string? UnavailableReason { get; private set; }

    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>The DBA scripts, in the order they are run.</summary>
    public static readonly string[] SchemaScripts =
        ["001_app_schema.sql", "002_latest_verifications_view.sql", "003_latest_verification_services_view.sql"];

    public async Task InitializeAsync()
    {
        // Only "Docker is not running" becomes a skip. Anything else, such as an image that cannot be
        // pulled, the database creation or a schema script, must fail the run.
        try
        {
            _container = new PostgreSqlBuilder(Image).Build();
            await _container.StartAsync();
        }
        catch (DockerUnavailableException ex)
        {
            UnavailableReason = $"Docker is not available, Postgres tests skipped: {ex.Message}";
            return;
        }

        ConnectionString = await CreateDatabaseAsync(DatabaseName, applySchema: true);
    }

    /// <summary>Creates another empty database in the same container and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync(string name, bool applySchema)
    {
        await using (var server = new NpgsqlConnection(_container!.GetConnectionString()))
            await server.ExecuteAsync($"CREATE DATABASE {name}");

        var connectionString = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = name,
            // The container runs on UTC, where a date stored as local time by mistake would still
            // look right. A session time zone an hour off UTC in July makes that mistake fail.
            Timezone = "Europe/London"
        }.ConnectionString;

        if (applySchema)
            foreach (var script in SchemaScripts)
                await ApplyScriptAsync(connectionString, script);
        return connectionString;
    }

    public Task DisposeAsync() => _container?.DisposeAsync().AsTask() ?? Task.CompletedTask;

    /// <summary>Deletes all rows so each test starts empty. Identity values are not reset.</summary>
    public void Reset()
    {
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Execute("TRUNCATE applications, repos, clusters CASCADE");
    }

    /// <summary>Runs one real DBA script as a whole, the way psql -f does.</summary>
    public static async Task ApplyScriptAsync(string connectionString, string scriptName)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "postgres", scriptName));

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.ExecuteAsync(script);
    }
}

/// <summary>All Postgres test classes share one container and database, so they run one at a time.</summary>
[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "Postgres";
}
