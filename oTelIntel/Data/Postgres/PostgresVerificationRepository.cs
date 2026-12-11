using System.Data;
using Dapper;
using Npgsql;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.Postgres;

/// <summary>
/// Verification runs, keyed by (application, cluster). Keeps the most recent
/// <paramref name="runsToKeepPerPair"/> runs for each pair; older ones are pruned on insert, and
/// their details go with them through ON DELETE CASCADE.
/// </summary>
public class PostgresVerificationRepository(
    string connectionString,
    int runsToKeepPerPair = SqliteVerificationRepository.DefaultRunsToKeepPerPair) : IVerificationRepository
{
    private const string RunColumns =
        """
        id, application_id AS ApplicationId, cluster_id AS ClusterId, verified_at AS VerifiedAt, success,
        error_message AS ErrorMessage, collector_reachable AS CollectorReachable,
        collector_receiving_traces AS CollectorReceivingTraces, collector_receiving_metrics AS CollectorReceivingMetrics,
        collector_receiving_logs AS CollectorReceivingLogs,
        collector_metrics_endpoint_unavailable AS CollectorMetricsEndpointUnavailable,
        collector_count_connector_endpoint_unavailable AS CollectorCountConnectorEndpointUnavailable,
        collector_log_scan AS CollectorLogScan, collector_log_scan_note AS CollectorLogScanNote
        """;

    public int Insert(int applicationId, int clusterId, ClusterVerificationResult result)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var id = connection.QuerySingle<int>(
            """
            INSERT INTO verifications (application_id, cluster_id, verified_at, success, error_message,
                                       collector_reachable, collector_receiving_traces, collector_receiving_metrics, collector_receiving_logs,
                                       collector_metrics_endpoint_unavailable, collector_count_connector_endpoint_unavailable,
                                       collector_log_scan, collector_log_scan_note)
            VALUES (@ApplicationId, @ClusterId, @VerifiedAt, @Success, @ErrorMessage,
                    @CollectorReachable, @CollectorReceivingTraces, @CollectorReceivingMetrics, @CollectorReceivingLogs,
                    @CollectorMetricsEndpointUnavailable, @CollectorCountConnectorEndpointUnavailable,
                    @CollectorLogScan, @CollectorLogScanNote)
            RETURNING id
            """,
            Parameters(VerificationRows.ToRun(applicationId, clusterId, result)),
            transaction);

        connection.Execute(
            """
            INSERT INTO verification_services (verification_id, seq, service_name, otel_service_name, has_traces, has_metrics, has_logs,
                                               found_in_cluster, k8s_service_name, otel_endpoint, k8s_otel_service_name, otel_endpoint_configured,
                                               emitting_traces, emitting_metrics, emitting_logs,
                                               traces_confirmed_at, metrics_confirmed_at, logs_confirmed_at,
                                               traces_count, metrics_count, logs_count)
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
            INSERT INTO verification_service_issues (verification_service_id, seq, message)
            SELECT id, @Seq, @Message FROM verification_services
            WHERE  verification_id = @VerificationId AND seq = @ServiceSeq
            """,
            VerificationRows.ToServiceIssues(id, result).Select(Parameters),
            transaction);

        connection.Execute(
            """
            INSERT INTO verification_collector_items (verification_id, kind, seq, detail)
            VALUES (@VerificationId, @Kind, @Seq, @Detail)
            """,
            VerificationRows.ToCollectorItems(id, result).Select(Parameters),
            transaction);

        connection.Execute(
            """
            DELETE FROM verifications
            WHERE  application_id = @ApplicationId AND cluster_id = @ClusterId
              AND  id NOT IN (SELECT id FROM verifications
                              WHERE  application_id = @ApplicationId AND cluster_id = @ClusterId
                              ORDER BY verified_at DESC, id DESC
                              LIMIT @Keep)
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId, Keep = runsToKeepPerPair },
            transaction);

        transaction.Commit();
        return id;
    }

    public Verification? GetLatest(int applicationId, int clusterId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        var run = connection.QuerySingleOrDefault<VerificationRows.Run>(
            $"""
            SELECT {RunColumns}
            FROM   verifications
            WHERE  application_id = @ApplicationId AND cluster_id = @ClusterId
            ORDER BY verified_at DESC, id DESC
            LIMIT 1
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId });
        if (run is null)
            return null;

        using var details = connection.QueryMultiple(
            """
            SELECT seq, service_name AS ServiceName, otel_service_name AS OtelServiceName,
                   has_traces AS HasTraces, has_metrics AS HasMetrics, has_logs AS HasLogs,
                   found_in_cluster AS FoundInCluster, k8s_service_name AS K8sServiceName, otel_endpoint AS OtelEndpoint,
                   k8s_otel_service_name AS K8sOtelServiceName, otel_endpoint_configured AS OtelEndpointConfigured,
                   emitting_traces AS EmittingTraces, emitting_metrics AS EmittingMetrics, emitting_logs AS EmittingLogs,
                   traces_confirmed_at AS TracesConfirmedAt, metrics_confirmed_at AS MetricsConfirmedAt,
                   logs_confirmed_at AS LogsConfirmedAt,
                   traces_count AS TracesCount, metrics_count AS MetricsCount, logs_count AS LogsCount
            FROM   verification_services
            WHERE  verification_id = @Id;

            SELECT s.seq AS ServiceSeq, i.seq, i.message
            FROM   verification_service_issues i
            JOIN   verification_services s ON s.id = i.verification_service_id
            WHERE  s.verification_id = @Id;

            SELECT kind, seq, detail
            FROM   verification_collector_items
            WHERE  verification_id = @Id;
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
        using var connection = new NpgsqlConnection(connectionString);
        return connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM verifications WHERE application_id = @ApplicationId AND cluster_id = @ClusterId",
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    public IReadOnlyList<VerificationSummary> GetRecentLatestPerPair(int limit)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<VerificationSummary>(
            """
            SELECT v.application_id AS ApplicationId, a.name AS ApplicationName,
                   v.cluster_id     AS ClusterId,     c.name AS ClusterName,
                   v.verified_at    AS VerifiedAt,    v.success
            FROM   verifications v
            JOIN   applications a ON a.id = v.application_id
            JOIN   clusters     c ON c.id = v.cluster_id
            WHERE  v.id = (SELECT v2.id FROM verifications v2
                           WHERE  v2.application_id = v.application_id AND v2.cluster_id = v.cluster_id
                           ORDER BY v2.verified_at DESC, v2.id DESC
                           LIMIT 1)
            ORDER BY v.verified_at DESC
            LIMIT @Limit
            """,
            new { Limit = limit })
            .ToList();
    }

    public int CountVerifiedClusters()
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.ExecuteScalar<int>("SELECT COUNT(DISTINCT cluster_id) FROM verifications");
    }

    // Npgsql only accepts Kind=Utc for timestamptz. DbType.DateTime maps to timestamptz.
    private static DynamicParameters Parameters(object row) =>
        VerificationRows.ToParameters(row, date => (date?.ToUniversalTime(), DbType.DateTime));
}
