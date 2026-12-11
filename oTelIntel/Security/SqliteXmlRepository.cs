using System.Xml.Linq;
using Dapper;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Data.Sqlite;

namespace oTelIntel.Security;

/// <summary>
/// Persists the Data Protection key ring in the app's own SQLite database
/// (<c>DataProtectionKeys</c> table). Portable by design: the key ring travels with the data and
/// survives container restarts with no PVC or cloud volume. The stored XML is itself encrypted at
/// rest by <see cref="MasterKeyXmlEncryptor"/> when a master key is configured.
/// </summary>
public sealed class SqliteXmlRepository(string connectionString) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var connection = new SqliteConnection(connectionString);
        return connection
            .Query<string>("SELECT Xml FROM DataProtectionKeys")
            .Select(xml => XElement.Parse(xml))
            .ToList();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);

        var name = string.IsNullOrEmpty(friendlyName) ? Guid.NewGuid().ToString() : friendlyName;

        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO DataProtectionKeys (FriendlyName, Xml)
            VALUES (@FriendlyName, @Xml)
            ON CONFLICT(FriendlyName) DO UPDATE SET Xml = excluded.Xml
            """,
            new { FriendlyName = name, Xml = element.ToString(SaveOptions.DisableFormatting) });
    }
}
