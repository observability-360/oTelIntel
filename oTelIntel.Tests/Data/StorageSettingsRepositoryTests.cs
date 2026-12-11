using Dapper;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;
using oTelIntel.Security;

namespace oTelIntel.Tests.Data;

public sealed class StorageSettingsRepositoryTests : IDisposable
{
    private const string Secret = "Server=sql;Database=otel;Password=SuperSecret123";

    private readonly SqliteConnection _keepAlive;
    private readonly SqliteStorageSettingsRepository _sut;

    public StorageSettingsRepositoryTests()
    {
        var cs = $"Data Source=StorageSettingsRepositoryTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(cs);
        _keepAlive.Open();
        DatabaseInitializer.Initialize(cs);
        _sut = new SqliteStorageSettingsRepository(cs, new DataProtectionSecretProtector(new EphemeralDataProtectionProvider()));
    }

    public void Dispose() => _keepAlive.Dispose();

    private string? RawConnectionString() =>
        _keepAlive.QuerySingleOrDefault<string?>("SELECT ConnectionString FROM StorageConfig WHERE Id = 1");

    [Fact]
    public void Get_WhenNothingSaved_ReturnsSqliteWithoutConnectionString()
    {
        var settings = _sut.Get();

        settings.Provider.Should().Be(StorageProvider.Sqlite);
        settings.HasConnectionString.Should().BeFalse();
    }

    [Fact]
    public void SaveConnectionString_RoundTripsAndStoresCiphertext()
    {
        _sut.SaveConnectionString(StorageProvider.SqlServer, Secret);

        _sut.Get().ConnectionString.Should().Be(Secret);
        RawConnectionString().Should().NotContain("SuperSecret123");
    }

    [Theory]
    [InlineData(StorageProvider.SqlServer)]
    [InlineData(StorageProvider.Postgres)]
    public void SaveConnectionString_RecordsWhichDatabaseItIsFor(StorageProvider provider)
    {
        _sut.SaveConnectionString(provider, Secret);

        _sut.Get().ConnectionProvider.Should().Be(provider);
    }

    [Fact]
    public void SaveConnectionString_ForAnotherDatabase_ReplacesBoth()
    {
        _sut.SaveConnectionString(StorageProvider.SqlServer, Secret);

        _sut.SaveConnectionString(StorageProvider.Postgres, "Host=pg");

        var settings = _sut.Get();
        settings.ConnectionString.Should().Be("Host=pg");
        settings.ConnectionProvider.Should().Be(StorageProvider.Postgres);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void SaveConnectionString_Empty_RemovesBoth(string? value)
    {
        _sut.SaveConnectionString(StorageProvider.Postgres, Secret);

        _sut.SaveConnectionString(StorageProvider.Postgres, value);

        var settings = _sut.Get();
        settings.HasConnectionString.Should().BeFalse();
        settings.ConnectionProvider.Should().BeNull();
    }

    [Fact]
    public void SaveConnectionString_ForSqlite_Throws()
    {
        var act = () => _sut.SaveConnectionString(StorageProvider.Sqlite, Secret);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(StorageProvider.SqlServer)]
    [InlineData(StorageProvider.Postgres)]
    public void SetProvider_StoresEveryExternalProvider_AndKeepsConnectionString(StorageProvider provider)
    {
        _sut.SaveConnectionString(StorageProvider.SqlServer, Secret);

        _sut.SetProvider(provider);

        var settings = _sut.Get();
        settings.Provider.Should().Be(provider);
        settings.ConnectionString.Should().Be(Secret);
    }

    [Fact]
    public void SaveConnectionString_KeepsProvider()
    {
        _sut.SetProvider(StorageProvider.SqlServer);

        _sut.SaveConnectionString(StorageProvider.SqlServer, Secret);

        _sut.Get().Provider.Should().Be(StorageProvider.SqlServer);
    }

    [Fact]
    public void UseSqlite_RecoveryCommand_SwitchesProviderBackAndKeepsConnectionString()
    {
        _sut.SaveConnectionString(StorageProvider.SqlServer, Secret);
        _sut.SetProvider(StorageProvider.SqlServer);

        StorageStartup.UseSqlite(_keepAlive.ConnectionString);

        var settings = _sut.Get();
        settings.Provider.Should().Be(StorageProvider.Sqlite);
        settings.ConnectionString.Should().Be(Secret);
    }

    [Fact]
    public void UseSqlite_OnDatabaseLastOpenedByAnOlderBuild_SwitchesProviderBack()
    {
        // An older build only has StorageSettings. Recovery runs before normal startup, so it must
        // move the setting across itself rather than fail on the missing StorageConfig table.
        var cs = $"Data Source=StorageSettingsRepositoryTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        using var legacy = new SqliteConnection(cs);
        legacy.Open();
        legacy.Execute(
            """
            CREATE TABLE StorageSettings (Id INTEGER PRIMARY KEY CHECK (Id = 1), Provider TEXT NOT NULL DEFAULT 'Sqlite', SqlServerConnectionString TEXT);
            INSERT INTO StorageSettings VALUES (1, 'SqlServer', 'ciphertext-cs');
            """);

        StorageStartup.UseSqlite(cs);

        legacy.QuerySingle<(string, string)>("SELECT Provider, ConnectionString FROM StorageConfig")
            .Should().Be(("Sqlite", "ciphertext-cs"));
    }
}
