using oTelIntel.Models;

namespace oTelIntel.Data;

/// <summary>The single storage setting row. Always local SQLite, so there is no external implementation.</summary>
public interface IStorageSettingsRepository
{
    /// <summary>The saved settings, or SQLite with no connection string when nothing has been saved.</summary>
    StorageSettings Get();

    /// <summary>
    /// Encrypts and stores the connection string for an external database, with which database it
    /// is for. Null or empty removes both.
    /// </summary>
    void SaveConnectionString(StorageProvider connectionProvider, string? connectionString);

    /// <summary>Records the provider to use from the next start. The connection string is untouched.</summary>
    void SetProvider(StorageProvider provider);
}
