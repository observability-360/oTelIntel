using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using oTelIntel.Data;
using oTelIntel.Data.Postgres;
using oTelIntel.Data.Sqlite;
using oTelIntel.Data.SqlServer;
using oTelIntel.Models;
using oTelIntel.Security;

namespace oTelIntel.Tests.Data;

public class StorageSelectionTests
{
    private sealed class FixedSettings(StorageSettings settings) : IStorageSettingsRepository
    {
        public StorageSettings Get() => settings;
        public void SaveConnectionString(StorageProvider connectionProvider, string? connectionString) { }
        public void SetProvider(StorageProvider provider) { }
    }

    private static ServiceProvider Build(StorageSettings settings)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ISecretProtector>(new DataProtectionSecretProtector(new EphemeralDataProtectionProvider()));
        services.AddStorage("Data Source=unused;Mode=Memory");
        services.AddSingleton<IStorageSettingsRepository>(new FixedSettings(settings)); // replaces the SQLite one
        return services.BuildServiceProvider();
    }

    private static StorageConnectionTesters Testers(params IStorageConnectionTester[] testers) => new(testers);

    // Registered repositories are wrapped for tracing; the provider checks look at what is inside.
    private static object Unwrap<T>(T repository) where T : class =>
        repository is TracedRepository<T> traced ? traced.Inner : repository;

    [Theory]
    [InlineData(StorageProvider.Sqlite, null)]
    [InlineData(StorageProvider.SqlServer, "Server=sql;Database=otel")]
    [InlineData(StorageProvider.Postgres, "Host=pg;Database=otel")]
    public void AddStorage_WrapsRepositoriesForTracing(StorageProvider provider, string? connectionString)
    {
        using var sp = Build(new StorageSettings
        {
            Provider = provider, ConnectionString = connectionString,
            ConnectionProvider = connectionString is null ? null : (StorageProvider?)provider
        });

        sp.GetRequiredService<IRepoRepository>().Should().BeAssignableTo<TracedRepository<IRepoRepository>>();
        sp.GetRequiredService<IClusterSecretRepository>().Should().BeAssignableTo<TracedRepository<IClusterSecretRepository>>();
    }

    [Fact]
    public void AddStorage_WhenSqlite_RegistersSqliteRepositories()
    {
        using var sp = Build(new StorageSettings());

        Unwrap(sp.GetRequiredService<IApplicationRepository>()).Should().BeOfType<SqliteApplicationRepository>();
        Unwrap(sp.GetRequiredService<IVerificationRepository>()).Should().BeOfType<SqliteVerificationRepository>();
        Unwrap(sp.GetRequiredService<IClusterMetadataRepository>()).Should().BeOfType<SqliteClusterMetadataRepository>();
    }

    [Fact]
    public void AddStorage_WhenSqlServer_RegistersSqlServerRepositories_ButKeepsSecretsLocal()
    {
        using var sp = Build(new StorageSettings
        {
            Provider = StorageProvider.SqlServer, ConnectionString = "Server=sql;Database=otel",
            ConnectionProvider = StorageProvider.SqlServer
        });

        Unwrap(sp.GetRequiredService<IApplicationRepository>()).Should().BeOfType<SqlServerApplicationRepository>();
        Unwrap(sp.GetRequiredService<IRepoRepository>()).Should().BeOfType<SqlServerRepoRepository>();
        Unwrap(sp.GetRequiredService<IApplicationRepoRepository>()).Should().BeOfType<SqlServerApplicationRepoRepository>();
        Unwrap(sp.GetRequiredService<IServiceRepository>()).Should().BeOfType<SqlServerServiceRepository>();
        Unwrap(sp.GetRequiredService<IClusterMetadataRepository>()).Should().BeOfType<SqlServerClusterMetadataRepository>();
        Unwrap(sp.GetRequiredService<IApplicationClusterRepository>()).Should().BeOfType<SqlServerApplicationClusterRepository>();
        Unwrap(sp.GetRequiredService<IVerificationRepository>()).Should().BeOfType<SqlServerVerificationRepository>();
        Unwrap(sp.GetRequiredService<IClusterSecretRepository>()).Should().BeOfType<SqliteClusterSecretRepository>();
    }

    [Fact]
    public void AddStorage_WhenPostgres_RegistersPostgresRepositories_ButKeepsSecretsLocal()
    {
        using var sp = Build(new StorageSettings
        {
            Provider = StorageProvider.Postgres, ConnectionString = "Host=pg;Database=otel",
            ConnectionProvider = StorageProvider.Postgres
        });

        Unwrap(sp.GetRequiredService<IApplicationRepository>()).Should().BeOfType<PostgresApplicationRepository>();
        Unwrap(sp.GetRequiredService<IRepoRepository>()).Should().BeOfType<PostgresRepoRepository>();
        Unwrap(sp.GetRequiredService<IApplicationRepoRepository>()).Should().BeOfType<PostgresApplicationRepoRepository>();
        Unwrap(sp.GetRequiredService<IServiceRepository>()).Should().BeOfType<PostgresServiceRepository>();
        Unwrap(sp.GetRequiredService<IClusterMetadataRepository>()).Should().BeOfType<PostgresClusterMetadataRepository>();
        Unwrap(sp.GetRequiredService<IApplicationClusterRepository>()).Should().BeOfType<PostgresApplicationClusterRepository>();
        Unwrap(sp.GetRequiredService<IVerificationRepository>()).Should().BeOfType<PostgresVerificationRepository>();
        Unwrap(sp.GetRequiredService<IClusterSecretRepository>()).Should().BeOfType<SqliteClusterSecretRepository>();
    }

    [Fact]
    public void AddStorage_RegistersATesterForEachExternalProvider()
    {
        using var sp = Build(new StorageSettings());
        var testers = sp.GetRequiredService<StorageConnectionTesters>();

        testers.For(StorageProvider.SqlServer).Should().BeOfType<SqlServerConnectionTester>();
        testers.For(StorageProvider.Postgres).Should().BeOfType<PostgresConnectionTester>();
    }

    [Theory]
    [InlineData(StorageProvider.SqlServer, StorageProvider.Postgres)]
    [InlineData(StorageProvider.Postgres, StorageProvider.SqlServer)]
    public void From_ConnectionStringForAnotherProvider_ThrowsWithRecoveryHint(StorageProvider provider, StorageProvider savedFor)
    {
        var act = () => StorageSelection.From(new StorageSettings
        {
            Provider = provider, ConnectionString = "cs", ConnectionProvider = savedFor
        });

        act.Should().Throw<InvalidOperationException>().WithMessage($"*set to {provider}*is for {savedFor}*storage use-sqlite*");
    }

    [Fact]
    public void From_ExternalProviderWithUnknownConnectionProvider_Throws()
    {
        var act = () => StorageSelection.From(new StorageSettings
        {
            Provider = StorageProvider.Postgres, ConnectionString = "cs"
        });

        act.Should().Throw<InvalidOperationException>().WithMessage("*no known database*");
    }

    [Fact]
    public void From_SqliteWithAConnectionStringSaved_SelectsSqlite()
    {
        var selection = StorageSelection.From(new StorageSettings
        {
            ConnectionString = "Host=pg", ConnectionProvider = StorageProvider.Postgres
        });

        selection.Provider.Should().Be(StorageProvider.Sqlite);
    }

    [Theory]
    [InlineData(StorageProvider.SqlServer)]
    [InlineData(StorageProvider.Postgres)]
    public void From_ExternalProviderWithoutConnectionString_ThrowsWithRecoveryHint(StorageProvider provider)
    {
        var act = () => StorageSelection.From(new StorageSettings { Provider = provider });

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{provider}*storage use-sqlite*");
    }

    [Theory]
    [InlineData(StorageProvider.Sqlite, false)]
    [InlineData(StorageProvider.SqlServer, true)]
    [InlineData(StorageProvider.Postgres, true)]
    public void IsExternal_IsTrueForEveryProviderButSqlite(StorageProvider provider, bool expected)
    {
        new StorageSelection(provider, "cs").IsExternal.Should().Be(expected);
    }

    [Fact]
    public void Testers_For_ReturnsTheTesterForThatProvider()
    {
        var sqlServer = new FakeStorageConnectionTester(StorageProvider.SqlServer);
        var postgres = new FakeStorageConnectionTester(StorageProvider.Postgres);

        Testers(sqlServer, postgres).For(StorageProvider.Postgres).Should().BeSameAs(postgres);
    }

    [Fact]
    public void Testers_For_UnregisteredProvider_ThrowsNamingIt()
    {
        var act = () => Testers(new FakeStorageConnectionTester(StorageProvider.SqlServer)).For(StorageProvider.Postgres);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Postgres*");
    }

    [Fact]
    public async Task EnsureUsableAsync_OnSqlite_DoesNotContactAnyTester()
    {
        var tester = new FakeStorageConnectionTester();

        await StorageStartup.EnsureUsableAsync(
            new StorageSelection(StorageProvider.Sqlite, null), Testers(tester), NullLogger.Instance, CancellationToken.None);

        tester.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task EnsureUsableAsync_OnUsableSqlServer_Succeeds()
    {
        var tester = new FakeStorageConnectionTester();

        var act = () => StorageStartup.EnsureUsableAsync(
            new StorageSelection(StorageProvider.SqlServer, "Server=sql"), Testers(tester), NullLogger.Instance, CancellationToken.None);

        await act.Should().NotThrowAsync();
        tester.Calls.Should().Equal("Server=sql");
    }

    [Fact]
    public async Task EnsureUsableAsync_UsesTheTesterForTheSelectedProvider()
    {
        var sqlServer = new FakeStorageConnectionTester(StorageProvider.SqlServer);
        var postgres = new FakeStorageConnectionTester(StorageProvider.Postgres);

        await StorageStartup.EnsureUsableAsync(
            new StorageSelection(StorageProvider.Postgres, "Host=pg"), Testers(sqlServer, postgres), NullLogger.Instance, CancellationToken.None);

        postgres.Calls.Should().Equal("Host=pg");
        sqlServer.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task EnsureUsableAsync_OnUnusableSqlServer_RefusesToStartWithRecoveryHint()
    {
        var tester = new FakeStorageConnectionTester { Result = FakeStorageConnectionTester.Failing("SQL Server returned error 53.") };

        var act = () => StorageStartup.EnsureUsableAsync(
            new StorageSelection(StorageProvider.SqlServer, "Server=sql"), Testers(tester), NullLogger.Instance, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*error 53*storage use-sqlite*");
    }
}
