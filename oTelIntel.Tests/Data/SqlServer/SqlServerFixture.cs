using System.Text.RegularExpressions;
using Dapper;
using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace oTelIntel.Tests.Data.SqlServer;

/// <summary>
/// One throwaway SQL Server container for the whole test run, with the db/sqlserver scripts
/// applied in order. When Docker is not available the fixture records why and the SQL Server tests skip, so
/// the suite still passes on machines without Docker.
/// </summary>
public sealed partial class SqlServerFixture : IAsyncLifetime
{
    // Pinned to the Testcontainers.MsSql 4.16.0 default image rather than a floating tag.
    private const string Image = "mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04";
    private const string DatabaseName = "oTelIntelTests";

    // Built in InitializeAsync, not here: Build() already checks Docker is reachable and throws.
    private MsSqlContainer? _container;

    /// <summary>Why the SQL Server tests are skipped, or null when SQL Server is available.</summary>
    public string? UnavailableReason { get; private set; }

    public string ConnectionString { get; private set; } = string.Empty;

    // Tables in an order where every table comes after the tables that reference it.
    private static readonly string[] TablesChildFirst =
        ["VerificationServiceIssues", "VerificationServices", "VerificationCollectorItems",
         "Verifications", "ApplicationClusters", "Clusters", "Services", "ApplicationRepos", "Repos", "Applications"];

    public async Task InitializeAsync()
    {
        // Only "Docker is not running" becomes a skip. Anything else, such as an image that cannot be
        // pulled, the database creation or the schema script, must fail the run.
        try
        {
            _container = new MsSqlBuilder(Image).Build();
            await _container.StartAsync();
        }
        catch (DockerUnavailableException ex)
        {
            UnavailableReason = $"Docker is not available, SQL Server tests skipped: {ex.Message}";
            return;
        }

        ConnectionString = await CreateDatabaseAsync(DatabaseName, applySchema: true);
    }

    /// <summary>Creates another empty database in the same container and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync(string name, bool applySchema)
    {
        await using (var master = new SqlConnection(_container!.GetConnectionString()))
            await master.ExecuteAsync($"CREATE DATABASE [{name}]");

        var connectionString = new SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            InitialCatalog = name
        }.ConnectionString;

        if (applySchema)
            await ApplySchemaAsync(connectionString);
        return connectionString;
    }

    public Task DisposeAsync() => _container?.DisposeAsync().AsTask() ?? Task.CompletedTask;

    /// <summary>Deletes all rows so each test starts empty. Identity values are not reset.</summary>
    public void Reset()
    {
        using var connection = new SqlConnection(ConnectionString);
        foreach (var table in TablesChildFirst)
            connection.Execute($"DELETE FROM dbo.[{table}]");
    }

    /// <summary>The DBA scripts, in the order they are run.</summary>
    public static readonly string[] SchemaScripts = ["002_app_schema.sql", "003_verification_details.sql", "004_latest_verifications_view.sql"];

    public static async Task ApplySchemaAsync(string connectionString)
    {
        foreach (var script in SchemaScripts)
            await ApplyScriptAsync(connectionString, script);
    }

    /// <summary>Runs one real DBA script, split on GO the way sqlcmd and SSMS do.</summary>
    public static async Task ApplyScriptAsync(string connectionString, string scriptName)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, scriptName));

        await using var connection = new SqlConnection(connectionString);
        foreach (var batch in GoSeparator().Split(script).Where(b => !string.IsNullOrWhiteSpace(b)))
            await connection.ExecuteAsync(batch);
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoSeparator();
}

/// <summary>All SQL Server test classes share one container and database, so they run one at a time.</summary>
[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}
