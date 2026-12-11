using oTelIntel.Data.Postgres;
using oTelIntel.Data.SqlServer;
using oTelIntel.Models;

namespace oTelIntel.Data;

/// <param name="Error">Why the value is rejected, safe to show: it never contains a value from the string.</param>
/// <param name="Warnings">Accepted, but insecure settings the admin should know about.</param>
public record ConnectionStringCheck(string? Error, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Error is null;
}

/// <summary>Server-side checks on an external database's connection string before it is stored.</summary>
public static class ConnectionStringValidator
{
    public static ConnectionStringCheck Check(StorageProvider provider, string connectionString) => provider switch
    {
        StorageProvider.SqlServer => SqlServerConnectionStringValidator.Check(connectionString),
        StorageProvider.Postgres  => PostgresConnectionStringValidator.Check(connectionString),
        _                         => new ConnectionStringCheck("Choose SQL Server or PostgreSQL.", [])
    };
}
