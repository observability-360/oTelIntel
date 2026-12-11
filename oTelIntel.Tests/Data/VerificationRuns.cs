using oTelIntel.Data;
using oTelIntel.Models;

namespace oTelIntel.Tests.Data;

/// <summary>Verification results for tests, and a shorthand for recording a run.</summary>
public static class VerificationRuns
{
    /// <summary>A minimal run: no services, collector defaults.</summary>
    public static ClusterVerificationResult Empty(DateTime scanAt, bool success = true) =>
        new() { Success = success, ScanAt = scanAt };

    /// <summary>
    /// A run that sets every field. Two services share a name (different repos can), one value is
    /// longer than 4000 characters and some text is non-ASCII, to catch truncation and varchar.
    /// </summary>
    public static ClusterVerificationResult Full(DateTime scanAt) => new()
    {
        Success = false,
        ErrorMessage = "Partial failure ☕ " + new string('x', 5000),
        ScanAt = scanAt,
        Services =
        [
            new ServiceVerificationStatus
            {
                ServiceName = "api", OtelServiceName = "checkout-api",
                HasTraces = true, HasMetrics = false, HasLogs = true,
                FoundInCluster = true, K8sServiceName = "checkout-api-svc",
                OtelEndpoint = "http://collector:4317", K8sOtelServiceName = "checkout-api",
                OtelEndpointConfigured = true,
                EmittingTraces = true, EmittingMetrics = false, EmittingLogs = null,
                TracesConfirmedAt = scanAt.AddMinutes(-3).AddTicks(7),
                MetricsConfirmedAt = null,
                LogsConfirmedAt = scanAt.AddDays(-1),
                // Above int range, to catch a 32-bit column. Null logs as the family was absent.
                TracesCount = 5_000_000_000L, MetricsCount = 0, LogsCount = null,
                Issues = ["No metrics", "Endpoint uses ☕"]
            },
            new ServiceVerificationStatus
            {
                ServiceName = "api", // same name, other repo
                FoundInCluster = false,
                Issues = ["Not found in cluster"]
            },
            new ServiceVerificationStatus { ServiceName = "worker" }
        ],
        Collector = new CollectorStatus
        {
            Reachable = true,
            ReceivingTraces = true, ReceivingMetrics = false, ReceivingLogs = true,
            Exporters = ["otlp/backend", "debug"],
            Issues = ["No Count Connector counter for spans"],
            MetricsEndpointUnavailable = true,
            CountConnectorEndpointUnavailable = false,
            LogScan = LogScanOutcome.AccessDenied,
            LogScanNote = "Log scan access denied (HTTP 403)",
            LogErrors = ["{\"level\":\"error\",\"msg\":\"export failed\"}", "2026-07-01\twarn\tcaller\tretrying"]
        }
    };

    public static int InsertRun(this IVerificationRepository repository, int applicationId, int clusterId,
        DateTime verifiedAt, bool success = true) =>
        repository.Insert(applicationId, clusterId, Empty(verifiedAt, success));
}
