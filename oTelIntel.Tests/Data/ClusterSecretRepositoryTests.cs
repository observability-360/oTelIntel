using Dapper;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Security;

namespace oTelIntel.Tests.Data;

public sealed class ClusterSecretRepositoryTests : IDisposable
{
    private const string SampleKubeConfig = "apiVersion: v1\nusers:\n- user:\n    token: super-secret-token";

    private readonly SqliteConnection _keepAlive;
    private readonly SqliteClusterSecretRepository _sut;

    public ClusterSecretRepositoryTests()
    {
        var connectionString = $"Data Source=ClusterSecretRepositoryTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(connectionString);
        _keepAlive.Open();
        DatabaseInitializer.Initialize(connectionString);

        _sut = new SqliteClusterSecretRepository(
            connectionString, new DataProtectionSecretProtector(new EphemeralDataProtectionProvider()));
    }

    public void Dispose() => _keepAlive.Dispose();

    private string? Raw(int clusterId) =>
        _keepAlive.QuerySingleOrDefault<string?>(
            "SELECT KubeConfigContent FROM ClusterSecrets WHERE ClusterId = @Id", new { Id = clusterId });

    private void SeedPlaintext(int clusterId, string content) =>
        _keepAlive.Execute(
            "INSERT INTO ClusterSecrets (ClusterId, KubeConfigContent) VALUES (@Id, @Content)",
            new { Id = clusterId, Content = content });

    [Fact]
    public void Get_WhenNoSecret_ReturnsNull()
    {
        _sut.Get(1).Should().BeNull();
    }

    [Fact]
    public void Set_ThenGet_RoundTripsAndStoresCiphertext()
    {
        _sut.Set(1, SampleKubeConfig);

        _sut.Get(1).Should().Be(SampleKubeConfig);
        Raw(1).Should().NotContain("super-secret-token");
    }

    [Fact]
    public void Set_Twice_ReplacesValue()
    {
        _sut.Set(1, SampleKubeConfig);
        _sut.Set(1, "replacement");

        _sut.Get(1).Should().Be("replacement");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Set_WithNullOrEmpty_RemovesSecret(string? value)
    {
        _sut.Set(1, SampleKubeConfig);

        _sut.Set(1, value);

        Raw(1).Should().BeNull();
    }

    [Fact]
    public void GetAll_ReturnsDecryptedValuesKeyedByCluster()
    {
        _sut.Set(1, "one");
        _sut.Set(2, "two");

        _sut.GetAll().Should().BeEquivalentTo(new Dictionary<int, string> { [1] = "one", [2] = "two" });
    }

    [Fact]
    public void DeleteOrphans_RemovesOnlySecretsForMissingClusters()
    {
        _sut.Set(1, "keep");
        _sut.Set(2, "orphan");
        _sut.Set(3, "orphan");

        var removed = _sut.DeleteOrphans([1, 4]);

        removed.Should().Be(2);
        _sut.GetAll().Keys.Should().Equal(1);
    }

    [Fact]
    public void DeleteOrphans_WithNoOrphans_RemovesNothing()
    {
        _sut.Set(1, "keep");

        _sut.DeleteOrphans([1]).Should().Be(0);
    }

    [Fact]
    public void EncryptLegacyPlaintext_EncryptsPlaintextRow_AndLeavesItDecryptable()
    {
        SeedPlaintext(1, SampleKubeConfig);

        var encrypted = _sut.EncryptLegacyPlaintext();

        encrypted.Should().Be(1);
        Raw(1).Should().NotContain("super-secret-token");
        _sut.Get(1).Should().Be(SampleKubeConfig);
    }

    [Fact]
    public void EncryptLegacyPlaintext_IsIdempotent_DoesNotReEncryptAlreadyEncryptedRows()
    {
        _sut.Set(1, SampleKubeConfig);
        var ciphertextBefore = Raw(1);

        _sut.EncryptLegacyPlaintext().Should().Be(0);
        Raw(1).Should().Be(ciphertextBefore);
    }
}
