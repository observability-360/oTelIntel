namespace oTelIntel.Models;

public enum StorageProvider { Sqlite, SqlServer, Postgres }

public static class StorageProviderExtensions
{
    /// <summary>The name shown to people: on the Settings page and in console commands.</summary>
    public static string DisplayName(this StorageProvider provider) => provider switch
    {
        StorageProvider.SqlServer => "SQL Server",
        StorageProvider.Postgres  => "PostgreSQL",
        _                         => "Local SQLite"
    };
}

/// <summary>Where the application data is stored. The settings themselves always live in local SQLite.</summary>
public class StorageSettings
{
    public StorageProvider Provider { get; set; } = StorageProvider.Sqlite;

    /// <summary>
    /// Decrypted connection string for the external store, or null when none has been saved. One
    /// value whichever provider is chosen, because data lives in exactly one place.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// The external database <see cref="ConnectionString"/> is for. Saved with it, before any
    /// switch, so it can differ from <see cref="Provider"/> until the switch is made.
    /// </summary>
    public StorageProvider? ConnectionProvider { get; set; }

    public bool HasConnectionString => !string.IsNullOrEmpty(ConnectionString);
}
