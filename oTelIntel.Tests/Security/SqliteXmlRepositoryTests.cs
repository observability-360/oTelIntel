using System.Xml.Linq;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using oTelIntel.Data;
using oTelIntel.Security;

namespace oTelIntel.Tests.Security;

public sealed class SqliteXmlRepositoryTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"dpkeys_{Guid.NewGuid():N}.db");
    private readonly string _connectionString;

    public SqliteXmlRepositoryTests()
    {
        _connectionString = $"Data Source={_dbPath}";
        DatabaseInitializer.Initialize(_connectionString);
    }

    [Fact]
    public void StoreElement_ThenGetAllElements_ReturnsStoredXml()
    {
        var sut = new SqliteXmlRepository(_connectionString);
        var element = new XElement("key", new XAttribute("id", "k1"), "payload");

        sut.StoreElement(element, "friendly-1");
        var all = sut.GetAllElements();

        all.Should().ContainSingle();
        XNode.DeepEquals(all.Single(), element).Should().BeTrue();
    }

    [Fact]
    public void StoreElement_WithSameFriendlyName_Upserts()
    {
        var sut = new SqliteXmlRepository(_connectionString);

        sut.StoreElement(new XElement("key", "first"), "same");
        sut.StoreElement(new XElement("key", "second"), "same");

        var all = sut.GetAllElements();
        all.Should().ContainSingle();
        all.Single().Value.Should().Be("second");
    }

    [Fact]
    public void StoreElement_WithEmptyFriendlyName_GeneratesAKeyAndPersists()
    {
        var sut = new SqliteXmlRepository(_connectionString);

        sut.StoreElement(new XElement("key", "value"), string.Empty);

        using var connection = new SqliteConnection(_connectionString);
        var count = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM DataProtectionKeys");
        count.Should().Be(1);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}
