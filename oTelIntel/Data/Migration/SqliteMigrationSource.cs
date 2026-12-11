using Dapper;
using Microsoft.Data.Sqlite;

namespace oTelIntel.Data.Migration;

/// <param name="Skipped">Rows whose parent no longer exists. The target's foreign keys would reject them.</param>
public record TableCopy(string Table, int Copied, int Skipped);

public record MigrationReport(IReadOnlyList<TableCopy> Tables);

/// <param name="Name">The SQLite table name, PascalCase. Each target maps it to its own naming.</param>
/// <param name="Identity">The table has a generated id that is copied as-is.</param>
/// <param name="Columns">The columns copied, in the order the select returns them.</param>
public sealed record SourceTable(string Name, bool Identity, IReadOnlyList<string> Columns, string SelectSql);

/// <param name="Rows">Keyed by column name, with dates as UTC <see cref="DateTime"/> and flags as <see cref="bool"/>.</param>
public sealed record SourceRows(SourceTable Table, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Skipped);

/// <summary>
/// The read side of the one-off migrations from local SQLite: which tables to copy, in dependency
/// order, without orphaned rows, and with values typed so any target accepts them. Kubeconfigs,
/// settings and the key ring are never read: they stay local.
/// </summary>
public sealed class SqliteMigrationSource(string sqliteConnectionString)
{
    // A run is copied only when its application and cluster are, and its details only with it.
    private const string CopiedRun =
        """
        EXISTS (SELECT 1 FROM Applications a WHERE a.Id = v.ApplicationId)
          AND  EXISTS (SELECT 1 FROM Clusters c WHERE c.Id = v.ClusterId)
        """;

    private static readonly string[] VerificationColumns =
        ["Id", "ApplicationId", "ClusterId", "VerifiedAt", "Success", "ErrorMessage",
         "CollectorReachable", "CollectorReceivingTraces", "CollectorReceivingMetrics", "CollectorReceivingLogs",
         "CollectorMetricsEndpointUnavailable", "CollectorCountConnectorEndpointUnavailable",
         "CollectorLogScan", "CollectorLogScanNote"];

    private static readonly string[] ServiceColumns =
        ["Id", "VerificationId", "Seq", "ServiceName", "OtelServiceName", "HasTraces", "HasMetrics", "HasLogs",
         "FoundInCluster", "K8sServiceName", "OtelEndpoint", "K8sOtelServiceName", "OtelEndpointConfigured",
         "EmittingTraces", "EmittingMetrics", "EmittingLogs", "TracesConfirmedAt", "MetricsConfirmedAt", "LogsConfirmedAt",
         "TracesCount", "MetricsCount", "LogsCount"];

    private static SourceTable Table(string name, bool identity, string alias, string[] columns, string fromAndWhere) =>
        new(name, identity, columns,
            $"SELECT {string.Join(", ", columns.Select(c => $"{alias}.{c}"))} {fromAndWhere}");

    /// <summary>Parents before children, so foreign keys are satisfied as rows arrive.</summary>
    public static readonly IReadOnlyList<SourceTable> Tables =
    [
        Table("Applications", true, "x", ["Id", "Name", "Description", "IsActive"], "FROM Applications x"),
        Table("Repos", true, "x", ["Id", "Name", "Url", "SourcePath", "LastAnalysedAt"], "FROM Repos x"),
        Table("ApplicationRepos", false, "x", ["ApplicationId", "RepoId"],
            """
            FROM ApplicationRepos x
            WHERE EXISTS (SELECT 1 FROM Applications a WHERE a.Id = x.ApplicationId)
              AND EXISTS (SELECT 1 FROM Repos r WHERE r.Id = x.RepoId)
            """),
        Table("Services", true, "s",
            ["Id", "RepoId", "Name", "Path", "Language", "OtelServiceName", "HasTraces", "HasMetrics", "HasLogs", "Include"],
            "FROM Services s WHERE EXISTS (SELECT 1 FROM Repos r WHERE r.Id = s.RepoId)"),
        // Kubeconfigs are not in this table: they stay in local ClusterSecrets.
        Table("Clusters", true, "x",
            ["Id", "Name", "UseInClusterConfig", "Namespace", "CollectorServiceName",
             "CountConnectorPort", "CountConnectorScrapeAttempts", "CountConnectorScrapeDelaySeconds"],
            "FROM Clusters x"),
        Table("ApplicationClusters", false, "x", ["ApplicationId", "ClusterId"],
            """
            FROM ApplicationClusters x
            WHERE EXISTS (SELECT 1 FROM Applications a WHERE a.Id = x.ApplicationId)
              AND EXISTS (SELECT 1 FROM Clusters c WHERE c.Id = x.ClusterId)
            """),
        Table("Verifications", true, "v", VerificationColumns, $"FROM Verifications v WHERE {CopiedRun}"),
        Table("VerificationServices", true, "s", ServiceColumns,
            $"""
            FROM   VerificationServices s
            JOIN   Verifications v ON v.Id = s.VerificationId
            WHERE  {CopiedRun}
            """),
        Table("VerificationServiceIssues", false, "i", ["VerificationServiceId", "Seq", "Message"],
            $"""
            FROM   VerificationServiceIssues i
            JOIN   VerificationServices s ON s.Id = i.VerificationServiceId
            JOIN   Verifications v ON v.Id = s.VerificationId
            WHERE  {CopiedRun}
            """),
        Table("VerificationCollectorItems", false, "c", ["VerificationId", "Kind", "Seq", "Detail"],
            $"""
            FROM   VerificationCollectorItems c
            JOIN   Verifications v ON v.Id = c.VerificationId
            WHERE  {CopiedRun}
            """)
    ];

    // Stored as ISO-8601 text in SQLite.
    private static readonly HashSet<string> DateColumns =
        ["LastAnalysedAt", "VerifiedAt", "TracesConfirmedAt", "MetricsConfirmedAt", "LogsConfirmedAt"];

    // Stored as 0/1 integers in SQLite. SQL Server's bit accepts the integer, but PostgreSQL has no
    // cast from bigint to boolean, so every target gets a real bool.
    private static readonly HashSet<string> FlagColumns =
        ["IsActive", "HasTraces", "HasMetrics", "HasLogs", "Include", "UseInClusterConfig", "Success",
         "CollectorReachable", "CollectorReceivingTraces", "CollectorReceivingMetrics", "CollectorReceivingLogs",
         "CollectorMetricsEndpointUnavailable", "CollectorCountConnectorEndpointUnavailable",
         "FoundInCluster", "OtelEndpointConfigured", "EmittingTraces", "EmittingMetrics", "EmittingLogs"];

    /// <summary>Reads every table, in <see cref="Tables"/> order.</summary>
    public async IAsyncEnumerable<SourceRows> ReadAllAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var source = new SqliteConnection(sqliteConnectionString);
        await source.OpenAsync(cancellationToken);

        foreach (var table in Tables)
        {
            var total = await source.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT COUNT(*) FROM {table.Name}", cancellationToken: cancellationToken));
            var rows = (await source.QueryAsync(new CommandDefinition(table.SelectSql, cancellationToken: cancellationToken)))
                .Cast<IDictionary<string, object?>>()
                .Select(Normalise)
                .ToList();
            yield return new SourceRows(table, rows, total - rows.Count);
        }
    }

    private static IReadOnlyDictionary<string, object?> Normalise(IDictionary<string, object?> row) =>
        row.ToDictionary(c => c.Key, c => c.Value switch
        {
            null => null,
            string text when DateColumns.Contains(c.Key) => ParseUtc(text),
            long flag when FlagColumns.Contains(c.Key) => flag != 0,
            var value => value
        });

    /// <summary>
    /// SQLite holds dates as ISO-8601 text written from UTC values. Text without a zone designator
    /// is still taken as UTC, because the app has only ever written UTC.
    /// </summary>
    internal static DateTime? ParseUtc(string text)
    {
        if (text.Length == 0)
            return null;

        var parsed = DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind);
        return parsed.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : parsed.ToUniversalTime();
    }
}
