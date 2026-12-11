using Microsoft.Data.SqlClient;

namespace oTelIntel.Data.SqlServer;

/// <summary>Server-side checks on a SQL Server connection string before it is stored.</summary>
public static class SqlServerConnectionStringValidator
{
    public static ConnectionStringCheck Check(string connectionString)
    {
        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException)
        {
            // The parser's message names the offending keyword, never a value, so it is safe to show.
            return new ConnectionStringCheck($"The connection string is not valid: {ex.Message}", []);
        }

        if (string.IsNullOrWhiteSpace(builder.DataSource))
            return new ConnectionStringCheck("The connection string must specify a server (Server or Data Source).", []);

        var warnings = new List<string>();
        if (builder.Encrypt == SqlConnectionEncryptOption.Optional)
            warnings.Add("Encrypt is disabled, so data and credentials may travel unencrypted.");
        if (builder.TrustServerCertificate)
            warnings.Add("TrustServerCertificate is enabled, so the server's identity is not verified.");

        return new ConnectionStringCheck(null, warnings);
    }
}
