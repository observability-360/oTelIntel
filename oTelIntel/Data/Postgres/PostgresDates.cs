using Dapper;

namespace oTelIntel.Data.Postgres;

/// <summary>
/// Date handling for timestamptz columns. Npgsql reads them back as Kind=Utc, so unlike SQL Server
/// no fix-up is needed on the way out. On the way in it rejects a DateTime that is not Kind=Utc, so
/// every value is converted first.
/// </summary>
internal static class PostgresDates
{
    public static void AddUtc(this DynamicParameters parameters, string name, DateTime value) =>
        parameters.Add(name, value.ToUniversalTime());
}
