using System.Data;
using Dapper;

namespace oTelIntel.Data.SqlServer;

/// <summary>
/// Date handling for datetime2 columns. Values are stored as UTC. They are read back with Kind=Utc,
/// because SQL Server returns Unspecified, which ToUniversalTime treats as local time.
/// </summary>
internal static class SqlServerDates
{
    public static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public static DateTime? AsUtc(DateTime? value) => value is null ? null : AsUtc(value.Value);

    /// <summary>
    /// Adds a UTC datetime2 parameter. Dapper's default for DateTime is the legacy datetime type,
    /// which rounds to about 3 ms and would lose precision on the way in.
    /// </summary>
    public static void AddUtc(this DynamicParameters parameters, string name, DateTime value) =>
        parameters.Add(name, value.ToUniversalTime(), DbType.DateTime2);
}
