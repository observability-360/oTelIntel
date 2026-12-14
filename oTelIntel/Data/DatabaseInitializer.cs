using System.Reflection;
using Dapper;
using Microsoft.Data.Sqlite;

namespace oTelIntel.Data;

public static class DatabaseInitializer
{
    public static void Initialize(string connectionString)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        var (schemaSql, migrationsSql) = LoadSchema();

        foreach (var statement in SplitStatements(schemaSql))
            connection.Execute(statement);

        // Reported without stopping startup, so an unusual older database cannot keep the app down.
        foreach (var failure in ApplyMigrations(connection, migrationsSql))
            Console.WriteLine($"WARNING: Database migration statement failed: {failure}");
    }

    /// <summary>Splits the embedded schema.sql into the table definitions and the migrations that follow them.</summary>
    internal static (string Schema, string Migrations) LoadSchema()
    {
        var sql = ReadEmbeddedSql("schema.sql");

        const string migrationMarker = "-- Migrations:";
        var migrationsStart = sql.IndexOf(migrationMarker, StringComparison.Ordinal);

        return migrationsStart >= 0
            ? (sql[..migrationsStart], sql[migrationsStart..])
            : (sql, string.Empty);
    }

    /// <summary>
    /// Runs every migration statement and returns the messages of those that failed unexpectedly.
    /// Migrations run on every start, so on a fresh or up-to-date database most of them fail because
    /// their change is already in place; those failures are expected and not returned.
    /// </summary>
    internal static IReadOnlyList<string> ApplyMigrations(SqliteConnection connection, string migrationsSql)
    {
        var failures = new List<string>();
        foreach (var statement in SplitStatements(migrationsSql))
        {
            try { connection.Execute(statement); }
            catch (SqliteException ex) when (IsAlreadyApplied(ex)) { }
            catch (Exception ex) { failures.Add(ex.Message); }
        }
        return failures;
    }

    /// <summary>
    /// True for the errors a migration statement raises when its change is already in place: adding a
    /// column that exists, or dropping or reading a column or table that has already been removed.
    /// </summary>
    internal static bool IsAlreadyApplied(SqliteException ex) =>
        ex.SqliteErrorCode == 1 // SQLITE_ERROR, the generic SQL error code these all share
        && (ex.Message.Contains("duplicate column name", StringComparison.Ordinal)
            || ex.Message.Contains("no such column", StringComparison.Ordinal)
            || ex.Message.Contains("no such table", StringComparison.Ordinal));

    private static IEnumerable<string> SplitStatements(string sql) =>
        sql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
           .Select(chunk => string.Join('\n',
               chunk.Split('\n').Where(line => !line.TrimStart().StartsWith("--"))))
           .Select(s => s.Trim())
           .Where(s => !string.IsNullOrWhiteSpace(s));

    private static string ReadEmbeddedSql(string filename)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith(filename, StringComparison.OrdinalIgnoreCase));

        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
