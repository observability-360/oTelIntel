using Npgsql;

namespace oTelIntel.Data.Postgres;

/// <summary>Server-side checks on a PostgreSQL connection string before it is stored.</summary>
public static class PostgresConnectionStringValidator
{
    public static ConnectionStringCheck Check(string connectionString)
    {
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException ex)
        {
            // The parser's message names the offending keyword, never a value, so it is safe to show.
            return new ConnectionStringCheck($"The connection string is not valid: {ex.Message}", []);
        }

        if (string.IsNullOrWhiteSpace(builder.Host))
            return new ConnectionStringCheck("The connection string must specify a server (Host).", []);

        var warnings = new List<string>();
        // Npgsql's default, Prefer, falls back to an unencrypted connection when the server allows it.
        if (builder.SslMode is SslMode.Disable or SslMode.Allow or SslMode.Prefer)
            warnings.Add($"SSL Mode is {builder.SslMode}, so data and credentials may travel unencrypted. Use VerifyFull.");
        else if (builder.SslMode == SslMode.Require)
            warnings.Add("SSL Mode is Require, so the server's identity is not verified. Use VerifyFull.");

        return new ConnectionStringCheck(null, warnings);
    }
}
