using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.Sqlite;

/// <summary>
/// Verification runs, keyed by (application, cluster). Keeps the most recent
/// <paramref name="runsToKeepPerPair"/> runs for each pair; older ones are pruned on insert, and
/// their details go with them through ON DELETE CASCADE.
/// </summary>
public class SqliteVerificationRepository(string connectionString, int runsToKeepPerPair = SqliteVerificationRepository.DefaultRunsToKeepPerPair) : IVerificationRepository
{
    public const int DefaultRunsToKeepPerPair = 20;

    private const string LatestRunForPair =
        """
        SELECT Id, ApplicationId, ClusterId, VerifiedAt, Success, ErrorMessage,
               CollectorReachable, CollectorReceivingTraces, CollectorReceivingMetrics, CollectorReceivingLogs,
               CollectorMetricsEndpointUnavailable, CollectorCountConnectorEndpointUnavailable,
               CollectorLogScan, CollectorLogScanNote
        FROM   Verifications
        WHERE  ApplicationId = @ApplicationId AND ClusterId = @ClusterId
        ORDER BY VerifiedAt DESC, Id DESC
        LIMIT 1
        """;

    private const string DetailsOfRun =
        """
        SELECT Seq, ServiceName, OtelServiceName, HasTraces, HasMetrics, HasLogs,
               FoundInCluster, K8sServiceName, OtelEndpoint, K8sOtelServiceName, OtelEndpointConfigured,
               EmittingTraces, EmittingMetrics, EmittingLogs, TracesConfirmedAt, MetricsConfirmedAt, LogsConfirmedAt,
               TracesCount, MetricsCount, LogsCount
        FROM   VerificationServices
        WHERE  VerificationId = @Id;

        SELECT s.Seq AS ServiceSeq, i.Seq, i.Message
        FROM   VerificationServiceIssues i
        JOIN   VerificationServices s ON s.Id = i.VerificationServiceId
        WHERE  s.VerificationId = @Id;

        SELECT Kind, Seq, Detail
        FROM   VerificationCollectorItems
        WHERE  VerificationId = @Id;
        """;

    public int Insert(int applicationId, int clusterId, ClusterVerificationResult result)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var id = connection.QuerySingle<int>(
            """
            INSERT INTO Verifications (ApplicationId, ClusterId, VerifiedAt, Success, ErrorMessage,
                                       CollectorReachable, CollectorReceivingTraces, CollectorReceivingMetrics, CollectorReceivingLogs,
                                       CollectorMetricsEndpointUnavailable, CollectorCountConnectorEndpointUnavailable,
                                       CollectorLogScan, CollectorLogScanNote)
            VALUES (@ApplicationId, @ClusterId, @VerifiedAt, @Success, @ErrorMessage,
                    @CollectorReachable, @CollectorReceivingTraces, @CollectorReceivingMetrics, @CollectorReceivingLogs,
                    @CollectorMetricsEndpointUnavailable, @CollectorCountConnectorEndpointUnavailable,
                    @CollectorLogScan, @CollectorLogScanNote);
            SELECT last_insert_rowid();
            """,
            Parameters(VerificationRows.ToRun(applicationId, clusterId, result)),
            transaction);

        connection.Execute(
            """
            INSERT INTO VerificationServices (VerificationId, Seq, ServiceName, OtelServiceName, HasTraces, HasMetrics, HasLogs,
                                              FoundInCluster, K8sServiceName, OtelEndpoint, K8sOtelServiceName, OtelEndpointConfigured,
                                              EmittingTraces, EmittingMetrics, EmittingLogs,
                                              TracesConfirmedAt, MetricsConfirmedAt, LogsConfirmedAt,
                                              TracesCount, MetricsCount, LogsCount)
            VALUES (@VerificationId, @Seq, @ServiceName, @OtelServiceName, @HasTraces, @HasMetrics, @HasLogs,
                    @FoundInCluster, @K8sServiceName, @OtelEndpoint, @K8sOtelServiceName, @OtelEndpointConfigured,
                    @EmittingTraces, @EmittingMetrics, @EmittingLogs,
                    @TracesConfirmedAt, @MetricsConfirmedAt, @LogsConfirmedAt,
                    @TracesCount, @MetricsCount, @LogsCount)
            """,
            VerificationRows.ToServices(id, result).Select(Parameters),
            transaction);

        connection.Execute(
            """
            INSERT INTO VerificationServiceIssues (VerificationServiceId, Seq, Message)
            SELECT Id, @Seq, @Message FROM VerificationServices
            WHERE  VerificationId = @VerificationId AND Seq = @ServiceSeq
            """,
            VerificationRows.ToServiceIssues(id, result).Select(Parameters),
            transaction);

        connection.Execute(
            """
            INSERT INTO VerificationCollectorItems (VerificationId, Kind, Seq, Detail)
            VALUES (@VerificationId, @Kind, @Seq, @Detail)
            """,
            VerificationRows.ToCollectorItems(id, result).Select(Parameters),
            transaction);

        connection.Execute(
            """
            DELETE FROM Verifications
            WHERE  ApplicationId = @ApplicationId AND ClusterId = @ClusterId
              AND  Id NOT IN (SELECT Id FROM Verifications
                              WHERE  ApplicationId = @ApplicationId AND ClusterId = @ClusterId
                              ORDER BY VerifiedAt DESC, Id DESC
                              LIMIT  @Keep)
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId, Keep = runsToKeepPerPair },
            transaction);

        transaction.Commit();
        return id;
    }

    public Verification? GetLatest(int applicationId, int clusterId)
    {
        using var connection = new SqliteConnection(connectionString);
        var run = connection.QuerySingleOrDefault<VerificationRows.Run>(
            LatestRunForPair, new { ApplicationId = applicationId, ClusterId = clusterId });
        if (run is null)
            return null;

        using var details = connection.QueryMultiple(DetailsOfRun, new { run.Id });
        return VerificationRows.ToVerification(
            run,
            details.Read<VerificationRows.Service>(),
            details.Read<VerificationRows.ServiceIssue>(),
            details.Read<VerificationRows.CollectorItem>());
    }

    public int CountRuns(int applicationId, int clusterId)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM Verifications WHERE ApplicationId = @ApplicationId AND ClusterId = @ClusterId",
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    /// <summary>The latest run of each pair, most recent first.</summary>
    public IReadOnlyList<VerificationSummary> GetRecentLatestPerPair(int limit)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<VerificationSummary>(
            """
            SELECT v.ApplicationId, a.Name AS ApplicationName,
                   v.ClusterId,     c.Name AS ClusterName,
                   v.VerifiedAt, v.Success
            FROM   Verifications v
            JOIN   Applications a ON a.Id = v.ApplicationId
            JOIN   Clusters     c ON c.Id = v.ClusterId
            WHERE  v.Id = (SELECT v2.Id FROM Verifications v2
                           WHERE  v2.ApplicationId = v.ApplicationId AND v2.ClusterId = v.ClusterId
                           ORDER BY v2.VerifiedAt DESC, v2.Id DESC
                           LIMIT 1)
            ORDER BY v.VerifiedAt DESC
            LIMIT  @Limit
            """,
            new { Limit = limit })
            .ToList();
    }

    public int CountVerifiedClusters()
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.ExecuteScalar<int>("SELECT COUNT(DISTINCT ClusterId) FROM Verifications");
    }

    // ISO 8601 round-trip format so text ordering matches time ordering.
    private static DynamicParameters Parameters(object row) =>
        VerificationRows.ToParameters(row, date => (date?.ToUniversalTime().ToString("o"), DbType.String));
}
