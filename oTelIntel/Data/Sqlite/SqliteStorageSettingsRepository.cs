using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Models;
using oTelIntel.Security;

namespace oTelIntel.Data.Sqlite;

public class SqliteStorageSettingsRepository(string connectionString, ISecretProtector secretProtector) : IStorageSettingsRepository
{
    public StorageSettings Get()
    {
        using var connection = new SqliteConnection(connectionString);
        var row = connection.QuerySingleOrDefault<Row>(
            "SELECT Provider, ConnectionString, ConnectionProvider FROM StorageConfig WHERE Id = 1");

        if (row is null)
            return new StorageSettings();

        return new StorageSettings
        {
            // The CHECK constraint limits the column to the enum names.
            Provider = Enum.Parse<StorageProvider>(row.Provider),
            ConnectionString = secretProtector.Unprotect(row.ConnectionString),
            ConnectionProvider = row.ConnectionProvider is null ? null : Enum.Parse<StorageProvider>(row.ConnectionProvider)
        };
    }

    private sealed class Row
    {
        public string Provider { get; set; } = string.Empty;
        public string? ConnectionString { get; set; }
        public string? ConnectionProvider { get; set; }
    }

    public void SaveConnectionString(StorageProvider connectionProvider, string? externalConnectionString)
    {
        if (connectionProvider == StorageProvider.Sqlite)
            throw new ArgumentException("A connection string is only saved for an external database.", nameof(connectionProvider));

        var hasValue = !string.IsNullOrEmpty(externalConnectionString);
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO StorageConfig (Id, ConnectionString, ConnectionProvider) VALUES (1, @ConnectionString, @ConnectionProvider)
            ON CONFLICT(Id) DO UPDATE SET ConnectionString = excluded.ConnectionString,
                                          ConnectionProvider = excluded.ConnectionProvider
            """,
            new
            {
                ConnectionString = hasValue ? secretProtector.Protect(externalConnectionString) : null,
                ConnectionProvider = hasValue ? connectionProvider.ToString() : null
            });
    }

    public void SetProvider(StorageProvider provider)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO StorageConfig (Id, Provider) VALUES (1, @Provider)
            ON CONFLICT(Id) DO UPDATE SET Provider = excluded.Provider
            """,
            new { Provider = provider.ToString() });
    }
}
