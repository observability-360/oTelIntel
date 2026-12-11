using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

/// <summary>
/// Verification runs, keyed by (application, cluster). Keeps the most recent
/// <paramref name="runsToKeepPerPair"/> runs for each pair; older ones are pruned on insert, and
/// their details go with them through ON DELETE CASCADE.
/// </summary>
public class SqlServerVerificationRepository(
    string connectionString,
    int runsToKeepPerPair = SqliteVerificationRepository.DefaultRunsToKeepPerPair) : IVerificationRepository
{
    public int Insert(int applicationId, int clusterId, ClusterVerificationResult result)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var id = connection.QuerySingle<int>(
            """
            INSERT INTO dbo.Verifications (ApplicationId, ClusterId, VerifiedAt, Success, ErrorMessage,
                                           CollectorReachable, CollectorReceivingTraces, CollectorReceivingMetrics, CollectorReceivingLogs,
                                           CollectorMetricsEndpointUnavailable, CollectorCountConnectorEndpointUnavailable,
                                           CollectorLogScan, CollectorLogScanNote)
            OUTPUT INSERTED.Id
            VALUES (@ApplicationId, @ClusterId, @VerifiedAt, @Success, @ErrorMessage,
                    @CollectorReachable, @CollectorReceivingTraces, @CollectorReceivingMetrics, @CollectorReceivingLogs,
                    @CollectorMetricsEndpointUnavailable, @CollectorCountConnectorEndpointUnavailable,
                    @CollectorLogScan, @CollectorLogScanNote)
            """,
            Parameters(VerificationRows.ToRun(applicationId, clusterId, result)),
            transaction);

        connection.Execute(
            """
            INSERT INTO dbo.VerificationServices (VerificationId, Seq, ServiceName, OtelServiceName, HasTraces, HasMetrics, HasLogs,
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
            INSERT INTO dbo.VerificationServiceIssues (VerificationServiceId, Seq, Message)
            SELECT Id, @Seq, @Message FROM dbo.VerificationServices
            WHERE  VerificationId = @VerificationId AND Seq = @ServiceSeq
            """,
            VerificationRows.ToServiceIssues(id, result).Select(Parameters),
            transaction);

        connection.Execute(
            """
            INSERT INTO dbo.VerificationCollectorItems (VerificationId, Kind, Seq, Detail)
            VALUES (@VerificationId, @Kind, @Seq, @Detail)
            """,
            VerificationRows.ToCollectorItems(id, result).Select(Parameters),
            transaction);

        connection.Execute(
            """
            DELETE FROM dbo.Verifications
            WHERE  ApplicationId = @ApplicationId AND ClusterId = @ClusterId
              AND  Id NOT IN (SELECT TOP (@Keep) Id FROM dbo.Verifications
                              WHERE  ApplicationId = @ApplicationId AND ClusterId = @ClusterId
                              ORDER BY VerifiedAt DESC, Id DESC)
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId, Keep = runsToKeepPerPair },
            transaction);

        transaction.Commit();
        return id;
    }

    public Verification? GetLatest(int applicationId, int clusterId)
    {
        using var connection = new SqlConnection(connectionString);
        var run = connection.QuerySingleOrDefault<VerificationRows.Run>(
            """
            SELECT TOP (1) Id, ApplicationId, ClusterId, VerifiedAt, Success, ErrorMessage,
                   CollectorReachable, CollectorReceivingTraces, CollectorReceivingMetrics, CollectorReceivingLogs,
                   CollectorMetricsEndpointUnavailable, CollectorCountConnectorEndpointUnavailable,
                   CollectorLogScan, CollectorLogScanNote
            FROM   dbo.Verifications
            WHERE  ApplicationId = @ApplicationId AND ClusterId = @ClusterId
            ORDER BY VerifiedAt DESC, Id DESC
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId });
        if (run is null)
            return null;

        run.VerifiedAt = SqlServerDates.AsUtc(run.VerifiedAt);
        using var details = connection.QueryMultiple(
            """
            SELECT Seq, ServiceName, OtelServiceName, HasTraces, HasMetrics, HasLogs,
                   FoundInCluster, K8sServiceName, OtelEndpoint, K8sOtelServiceName, OtelEndpointConfigured,
                   EmittingTraces, EmittingMetrics, EmittingLogs, TracesConfirmedAt, MetricsConfirmedAt, LogsConfirmedAt,
                   TracesCount, MetricsCount, LogsCount
            FROM   dbo.VerificationServices
            WHERE  VerificationId = @Id;

            SELECT s.Seq AS ServiceSeq, i.Seq, i.Message
            FROM   dbo.VerificationServiceIssues i
            JOIN   dbo.VerificationServices s ON s.Id = i.VerificationServiceId
            WHERE  s.VerificationId = @Id;

            SELECT Kind, Seq, Detail
            FROM   dbo.VerificationCollectorItems
            WHERE  VerificationId = @Id;
            """,
            new { run.Id });
        return VerificationRows.ToVerification(
            run,
            details.Read<VerificationRows.Service>(),
            details.Read<VerificationRows.ServiceIssue>(),
            details.Read<VerificationRows.CollectorItem>());
    }

    public int CountRuns(int applicationId, int clusterId)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM dbo.Verifications WHERE ApplicationId = @ApplicationId AND ClusterId = @ClusterId",
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    public IReadOnlyList<VerificationSummary> GetRecentLatestPerPair(int limit)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<VerificationSummary>(
            """
            SELECT TOP (@Limit)
                   v.ApplicationId, a.Name AS ApplicationName,
                   v.ClusterId,     c.Name AS ClusterName,
                   v.VerifiedAt, v.Success
            FROM   dbo.Verifications v
            JOIN   dbo.Applications a ON a.Id = v.ApplicationId
            JOIN   dbo.Clusters     c ON c.Id = v.ClusterId
            WHERE  v.Id = (SELECT TOP (1) v2.Id FROM dbo.Verifications v2
                           WHERE  v2.ApplicationId = v.ApplicationId AND v2.ClusterId = v.ClusterId
                           ORDER BY v2.VerifiedAt DESC, v2.Id DESC)
            ORDER BY v.VerifiedAt DESC
            """,
            new { Limit = limit })
            .Select(s => { s.VerifiedAt = SqlServerDates.AsUtc(s.VerifiedAt); return s; })
            .ToList();
    }

    public int CountVerifiedClusters()
    {
        using var connection = new SqlConnection(connectionString);
        return connection.ExecuteScalar<int>("SELECT COUNT(DISTINCT ClusterId) FROM dbo.Verifications");
    }

    // datetime2, not Dapper's default of the legacy datetime type, which would round to about 3 ms.
    private static DynamicParameters Parameters(object row) =>
        VerificationRows.ToParameters(row, date => (date?.ToUniversalTime(), DbType.DateTime2));
}
