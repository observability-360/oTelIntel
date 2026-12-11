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

        var sql = ReadEmbeddedSql("schema.sql");

        const string migrationMarker = "-- Migrations:";
        var migrationsStart = sql.IndexOf(migrationMarker, StringComparison.Ordinal);

        var schemaSql     = migrationsStart >= 0 ? sql[..migrationsStart] : sql;
        var migrationsSql = migrationsStart >= 0 ? sql[migrationsStart..] : string.Empty;

        foreach (var statement in SplitStatements(schemaSql))
            connection.Execute(statement);

        // Migration statements are applied once. On a fresh DB the ALTER TABLE calls
        var splitSql = SplitStatements(migrationsSql).ToList<string>(); ;
        foreach (var statement in splitSql)
            try { connection.Execute(statement); }
            catch(Exception ex) {
                Console.WriteLine($"Migration statement failed: {ex.Message}"); 
                /* already applied */
            }
    }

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
