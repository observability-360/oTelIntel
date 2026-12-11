using System.Reflection;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Npgsql;
using oTelIntel.Data;
using oTelIntel.Data.Postgres;
using oTelIntel.Data.Sqlite;
using oTelIntel.Data.SqlServer;
using oTelIntel.Tests.Data.Postgres;
using oTelIntel.Tests.Data.SqlServer;

namespace oTelIntel.Tests.Data.Contracts;

/// <summary>Every repository for one storage provider, all pointing at the same empty database.</summary>
public sealed record Stores(
    IApplicationRepository Applications,
    IRepoRepository Repos,
    IApplicationRepoRepository ApplicationRepos,
    IServiceRepository Services,
    IClusterMetadataRepository Clusters,
    IApplicationClusterRepository ApplicationClusters,
    IVerificationRepository Verifications);

/// <summary>Supplies <see cref="Stores"/> for one provider. Reading <see cref="Stores"/> may skip the test.</summary>
public abstract class StoreProvider : IDisposable
{
    /// <summary>Retention used by every contract so pruning behaves the same for both providers.</summary>
    public const int RunsToKeepPerPair = 3;

    public abstract Stores Stores { get; }

    /// <summary>How far a stored instant may be from the value written. Zero means exact.</summary>
    public virtual TimeSpan DatePrecision => TimeSpan.Zero;

    /// <summary>Rows in a table, for checking effects no repository method exposes, such as cascades.</summary>
    public abstract int CountRows(string table);

    /// <summary>Runs a query directly, for objects no repository reads, such as reporting views.</summary>
    public abstract IReadOnlyList<T> Query<T>(string sql);

    public virtual void Dispose() { }
}

public sealed class SqliteStoreProvider : StoreProvider
{
    private readonly SqliteConnection _keepAlive;

    public SqliteStoreProvider()
    {
        var cs = ConnectionString = $"Data Source=Contract_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        // A shared in-memory database only exists while a connection holds it.
        _keepAlive = new SqliteConnection(cs);
        _keepAlive.Open();
        DatabaseInitializer.Initialize(cs);

        Stores = new Stores(
            new SqliteApplicationRepository(cs),
            new SqliteRepoRepository(cs),
            new SqliteApplicationRepoRepository(cs),
            new SqliteServiceRepository(cs),
            new SqliteClusterMetadataRepository(cs),
            new SqliteApplicationClusterRepository(cs),
            new SqliteVerificationRepository(cs, RunsToKeepPerPair));
    }

    public override Stores Stores { get; }

    public string ConnectionString { get; }

    public override int CountRows(string table) =>
        _keepAlive.ExecuteScalar<int>($"SELECT COUNT(*) FROM [{table}]");

    public override IReadOnlyList<T> Query<T>(string sql) => _keepAlive.Query<T>(sql).ToList();

    public override void Dispose() => _keepAlive.Dispose();
}

public sealed class SqlServerStoreProvider : StoreProvider
{
    private readonly SqlServerFixture _fixture;
    private readonly Stores? _stores;

    public SqlServerStoreProvider(SqlServerFixture fixture)
    {
        _fixture = fixture;
        if (fixture.UnavailableReason is not null)
            return;

        fixture.Reset();
        var cs = fixture.ConnectionString;
        _stores = new Stores(
            new SqlServerApplicationRepository(cs),
            new SqlServerRepoRepository(cs),
            new SqlServerApplicationRepoRepository(cs),
            new SqlServerServiceRepository(cs),
            new SqlServerClusterMetadataRepository(cs),
            new SqlServerApplicationClusterRepository(cs),
            new SqlServerVerificationRepository(cs, RunsToKeepPerPair));
    }

    public override Stores Stores
    {
        get
        {
            Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason);
            return _stores!;
        }
    }

    public override int CountRows(string table)
    {
        using var connection = new SqlConnection(_fixture.ConnectionString);
        return connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM dbo.[{table}]");
    }

    public override IReadOnlyList<T> Query<T>(string sql)
    {
        using var connection = new SqlConnection(_fixture.ConnectionString);
        return connection.Query<T>(sql).ToList();
    }
}

/// <summary>
/// The contracts' raw SQL uses the PascalCase names of SQLite and SQL Server. Postgres names are
/// snake_case, so this provider translates the SQL and maps snake_case columns back to properties.
/// Repositories are not translated: their own SQL and aliases are what the contracts test.
/// </summary>
public sealed partial class PostgresStoreProvider : StoreProvider
{
    private readonly PostgresFixture _fixture;
    private readonly Stores? _stores;

    public PostgresStoreProvider(PostgresFixture fixture)
    {
        _fixture = fixture;
        if (fixture.UnavailableReason is not null)
            return;

        fixture.Reset();
        var cs = fixture.ConnectionString;
        _stores = new Stores(
            new PostgresApplicationRepository(cs),
            new PostgresRepoRepository(cs),
            new PostgresApplicationRepoRepository(cs),
            new PostgresServiceRepository(cs),
            new PostgresClusterMetadataRepository(cs),
            new PostgresApplicationClusterRepository(cs),
            new PostgresVerificationRepository(cs, RunsToKeepPerPair));
    }

    public override Stores Stores
    {
        get
        {
            Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason);
            return _stores!;
        }
    }

    /// <summary>timestamptz keeps microseconds, so the 7th digit of a .NET tick is rounded away.</summary>
    public override TimeSpan DatePrecision => TimeSpan.FromMicroseconds(1);

    public override int CountRows(string table)
    {
        using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        return connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM {ToSnakeCase(table)}");
    }

    public override IReadOnlyList<T> Query<T>(string sql)
    {
        if (typeof(T).IsClass && typeof(T) != typeof(string))
            SqlMapper.SetTypeMap(typeof(T), new CustomPropertyTypeMap(typeof(T), MatchIgnoringUnderscores));

        using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        return connection.Query<T>(ToSnakeCaseIdentifiers(sql)).ToList();
    }

    /// <summary>
    /// Rewrites PascalCase words (ApplicationName, K8sServiceName) as snake_case. SQL keywords are
    /// written in capitals in the contracts, so they never match. String literals are not special-cased.
    /// </summary>
    internal static string ToSnakeCaseIdentifiers(string sql) =>
        PascalCaseWord().Replace(sql, m => ToSnakeCase(m.Value));

    internal static string ToSnakeCase(string name) =>
        WordBoundary().Replace(name, "_$1").ToLowerInvariant();

    // Dapper's delegate is declared non-nullable, but null is how it is told a column has no property.
    private static PropertyInfo MatchIgnoringUnderscores(Type type, string column) =>
        type.GetProperties().FirstOrDefault(p =>
            string.Equals(p.Name, column.Replace("_", ""), StringComparison.OrdinalIgnoreCase))!;

    [GeneratedRegex(@"\b[A-Z][a-z0-9][A-Za-z0-9]*\b")]
    private static partial Regex PascalCaseWord();

    [GeneratedRegex(@"(?<=[a-z0-9])([A-Z])")]
    private static partial Regex WordBoundary();
}
