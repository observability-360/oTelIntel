using Dapper;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using oTelIntel.Data;
using oTelIntel.Security;

namespace oTelIntel.Tests.Security;

/// <summary>
/// Verifies the real Program.cs Data Protection composition end to end: the key ring is persisted
/// through <see cref="SqliteXmlRepository"/> and (when a master key is configured) encrypted at rest
/// through <see cref="MasterKeyXmlEncryptor"/>.
/// </summary>
public sealed class DataProtectionWiringTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"dpwire_{Guid.NewGuid():N}.db");
    private readonly string _connectionString;

    public DataProtectionWiringTests()
    {
        _connectionString = $"Data Source={_dbPath}";
        DatabaseInitializer.Initialize(_connectionString);
    }

    private ServiceProvider BuildProvider(MasterKeyProtector masterKeyProtector)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(masterKeyProtector);
        services.AddSingleton(new SqliteXmlRepository(_connectionString));
        services.AddSingleton<MasterKeyXmlEncryptor>();

        services.AddDataProtection().SetApplicationName("oTelIntel");
        services.AddOptions<KeyManagementOptions>()
            .Configure<SqliteXmlRepository, MasterKeyXmlEncryptor>((options, repository, encryptor) =>
            {
                options.XmlRepository = repository;
                if (masterKeyProtector.IsConfigured)
                    options.XmlEncryptor = encryptor;
            });

        return services.BuildServiceProvider();
    }

    private string StoredKeyRingXml()
    {
        using var connection = new SqliteConnection(_connectionString);
        return string.Concat(connection.Query<string>("SELECT Xml FROM DataProtectionKeys"));
    }

    [Fact]
    public void WithMasterKey_KeyRingIsPersistedToSqlite_AndEncryptedAtRest()
    {
        using var provider = BuildProvider(new MasterKeyProtector("integration-master-key"));
        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("test");

        var ciphertext = protector.Protect("payload"); // forces key-ring creation + persistence
        protector.Unprotect(ciphertext).Should().Be("payload");

        var keyRing = StoredKeyRingXml();
        keyRing.Should().NotBeEmpty();
        keyRing.Should().Contain(MasterKeyXmlEncryptor.ElementName); // our encryptor ran
        keyRing.Should().NotContain("<masterKey");                   // raw key material not in cleartext
    }

    [Fact]
    public void WithoutMasterKey_KeyRingIsPersistedToSqlite_Unencrypted()
    {
        using var provider = BuildProvider(new MasterKeyProtector(masterKey: null));
        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("test");

        protector.Protect("payload");

        var keyRing = StoredKeyRingXml();
        keyRing.Should().NotBeEmpty();
        keyRing.Should().NotContain(MasterKeyXmlEncryptor.ElementName); // no encryptor configured
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}
