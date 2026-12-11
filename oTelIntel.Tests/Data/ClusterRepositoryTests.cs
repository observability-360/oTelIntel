using Dapper;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;
using oTelIntel.Security;

namespace oTelIntel.Tests.Data;

/// <summary>The cluster repository as the app uses it: SQLite metadata plus the local secret store.</summary>
public sealed class ClusterRepositoryTests : IDisposable
{
    private const string SampleKubeConfig =
        "apiVersion: v1\nkind: Config\nusers:\n- name: admin\n  user:\n    token: super-secret-token";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"clusters_{Guid.NewGuid():N}.db");
    private readonly string _connectionString;
    private readonly ClusterRepository _sut;

    public ClusterRepositoryTests()
    {
        _connectionString = $"Data Source={_dbPath}";
        DatabaseInitializer.Initialize(_connectionString);
        var protector = new DataProtectionSecretProtector(new EphemeralDataProtectionProvider());
        _sut = new ClusterRepository(
            new SqliteClusterMetadataRepository(_connectionString),
            new SqliteClusterSecretRepository(_connectionString, protector));
    }

    private string? RawKubeConfig(int id)
    {
        using var connection = new SqliteConnection(_connectionString);
        return connection.QuerySingleOrDefault<string?>(
            "SELECT KubeConfigContent FROM ClusterSecrets WHERE ClusterId = @Id", new { Id = id });
    }

    private string? LegacyColumn(int id)
    {
        using var connection = new SqliteConnection(_connectionString);
        return connection.QuerySingleOrDefault<string?>(
            "SELECT KubeConfigContent FROM Clusters WHERE Id = @Id", new { Id = id });
    }

    private static Cluster NewCluster(string? kubeConfig, bool inCluster = false) => new()
    {
        Name = "test-cluster",
        UseInClusterConfig = inCluster,
        KubeConfigContent = kubeConfig,
        Namespace = "default"
    };

    [Fact]
    public void Insert_ThenGetById_RoundTripsKubeConfig()
    {
        var id = _sut.Insert(NewCluster(SampleKubeConfig));

        _sut.GetById(id)!.KubeConfigContent.Should().Be(SampleKubeConfig);
    }

    [Fact]
    public void Insert_StoresKubeConfigAsCiphertextInClusterSecrets()
    {
        var id = _sut.Insert(NewCluster(SampleKubeConfig));

        var stored = RawKubeConfig(id);
        stored.Should().NotBeNull();
        stored.Should().NotContain("super-secret-token");
    }

    [Fact]
    public void Insert_NeverWritesLegacyColumn()
    {
        var id = _sut.Insert(NewCluster(SampleKubeConfig));

        LegacyColumn(id).Should().BeNull();
    }

    [Fact]
    public void Insert_WithInClusterConfig_StoresNoSecret()
    {
        var id = _sut.Insert(NewCluster(kubeConfig: null, inCluster: true));

        RawKubeConfig(id).Should().BeNull();
        _sut.GetById(id)!.KubeConfigContent.Should().BeNull();
    }

    [Fact]
    public void GetById_WhenMissing_ReturnsNull()
    {
        _sut.GetById(999).Should().BeNull();
    }

    [Fact]
    public void Update_WithSentinelPreserved_LeavesCiphertextUnchanged_AndStillDecrypts()
    {
        var id = _sut.Insert(NewCluster(SampleKubeConfig));
        var ciphertextBefore = RawKubeConfig(id);

        // Mirrors the controller's "unchanged" path: updateKubeConfig:false leaves the secret alone.
        var edited = NewCluster(kubeConfig: null);
        edited.Id = id;
        edited.Name = "renamed-cluster";
        _sut.Update(edited, updateKubeConfig: false);

        var roundTripped = _sut.GetById(id)!;
        RawKubeConfig(id).Should().Be(ciphertextBefore);
        roundTripped.Name.Should().Be("renamed-cluster");
        roundTripped.KubeConfigContent.Should().Be(SampleKubeConfig);
    }

    [Fact]
    public void Update_WithNewKubeConfig_ReEncryptsAndRoundTrips()
    {
        var id = _sut.Insert(NewCluster(SampleKubeConfig));
        const string replacement = "apiVersion: v1\nkind: Config\n# replaced";

        var edited = NewCluster(replacement);
        edited.Id = id;
        _sut.Update(edited, updateKubeConfig: true);

        RawKubeConfig(id).Should().NotContain("# replaced");
        _sut.GetById(id)!.KubeConfigContent.Should().Be(replacement);
    }

    [Fact]
    public void Update_SwitchingToInClusterConfig_RemovesSecret()
    {
        var id = _sut.Insert(NewCluster(SampleKubeConfig));

        var edited = NewCluster(kubeConfig: null, inCluster: true);
        edited.Id = id;
        _sut.Update(edited, updateKubeConfig: true);

        RawKubeConfig(id).Should().BeNull();
    }

    [Fact]
    public void GetAll_AttachesEachClustersKubeConfig()
    {
        var withConfig = _sut.Insert(NewCluster(SampleKubeConfig));
        var inCluster = _sut.Insert(NewCluster(kubeConfig: null, inCluster: true));

        var all = _sut.GetAll().ToDictionary(c => c.Id);

        all[withConfig].KubeConfigContent.Should().Be(SampleKubeConfig);
        all[inCluster].KubeConfigContent.Should().BeNull();
    }

    [Fact]
    public void Delete_RemovesClusterAndSecret()
    {
        var id = _sut.Insert(NewCluster(SampleKubeConfig));

        _sut.Delete(id);

        _sut.GetById(id).Should().BeNull();
        RawKubeConfig(id).Should().BeNull();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}
