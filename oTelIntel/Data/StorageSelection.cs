using oTelIntel.Models;

namespace oTelIntel.Data;

/// <summary>
/// The storage provider this process is running on, read once at startup. The saved setting can
/// change while the app runs (Settings page), but that only takes effect after a restart.
/// </summary>
public sealed record StorageSelection(StorageProvider Provider, string? ConnectionString)
{
    /// <summary>True when application data is in an external database rather than local SQLite.</summary>
    public bool IsExternal => Provider != StorageProvider.Sqlite;

    public static StorageSelection From(StorageSettings settings)
    {
        if (settings.Provider != StorageProvider.Sqlite && !settings.HasConnectionString)
            throw new InvalidOperationException(
                $"Storage is set to {settings.Provider} but no connection string is saved. " +
                "Run 'oTelIntel storage use-sqlite' to switch back.");

        if (settings.Provider != StorageProvider.Sqlite && settings.ConnectionProvider != settings.Provider)
            throw new InvalidOperationException(
                $"Storage is set to {settings.Provider} but the saved connection string is for " +
                $"{settings.ConnectionProvider?.ToString() ?? "no known database"}. " +
                "Run 'oTelIntel storage use-sqlite' to switch back.");

        return new StorageSelection(settings.Provider, settings.ConnectionString);
    }
}
