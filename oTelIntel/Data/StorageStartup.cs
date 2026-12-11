using Microsoft.Data.Sqlite;

namespace oTelIntel.Data;

public static class StorageStartup
{
    /// <summary>
    /// Refuses to start on an external store that is not usable. Falling back to SQLite silently
    /// would show stale or empty data as if it were current.
    /// </summary>
    public static async Task EnsureUsableAsync(
        StorageSelection selection, StorageConnectionTesters testers, ILogger logger, CancellationToken cancellationToken)
    {
        if (!selection.IsExternal)
            return;

        var check = await testers.For(selection.Provider).CheckAsync(selection.ConnectionString!, cancellationToken);
        if (check.IsSuccess)
        {
            logger.LogInformation("Application data is stored in {StorageProvider}", selection.Provider);
            return;
        }

        logger.LogCritical("Storage is set to {StorageProvider} but it is not usable: {Reason}", selection.Provider, check.Error!.Message);
        throw new InvalidOperationException(
            $"Storage is set to {selection.Provider} but it is not usable: {check.Error.Message} " +
            "Fix the database, or run 'oTelIntel storage use-sqlite' to switch back to local SQLite.");
    }

    /// <summary>
    /// Console recovery for when the app will not start on an external store: switches the saved
    /// provider back to SQLite without touching the connection string. Needs no web host or secrets.
    /// </summary>
    public static void UseSqlite(string sqliteConnectionString)
    {
        // This runs before the normal startup, so on a database last opened by an older build the
        // setting may not have been moved into StorageConfig yet.
        DatabaseInitializer.Initialize(sqliteConnectionString);

        using var connection = new SqliteConnection(sqliteConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE StorageConfig SET Provider = 'Sqlite' WHERE Id = 1";
        command.ExecuteNonQuery();
    }
}
