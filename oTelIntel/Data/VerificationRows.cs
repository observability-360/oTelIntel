using System.Data;
using System.Reflection;
using Dapper;
using oTelIntel.Models;

namespace oTelIntel.Data;

/// <summary>
/// Row shapes of the verification tables and the mapping between them and a
/// <see cref="ClusterVerificationResult"/>. Shared by both providers so they store the same thing.
/// Details are keyed by position (Seq) rather than service name, because services in different
/// repos of one application can share a name.
/// </summary>
internal static class VerificationRows
{
    public const string Exporter = "Exporter";
    public const string Issue = "Issue";
    public const string LogError = "LogError";

    public sealed class Run
    {
        public int Id { get; set; }
        public int ApplicationId { get; set; }
        public int ClusterId { get; set; }
        public DateTime VerifiedAt { get; set; }
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public bool CollectorReachable { get; set; }
        public bool CollectorReceivingTraces { get; set; }
        public bool CollectorReceivingMetrics { get; set; }
        public bool CollectorReceivingLogs { get; set; }
        public bool CollectorMetricsEndpointUnavailable { get; set; }
        public bool CollectorCountConnectorEndpointUnavailable { get; set; }
        public string CollectorLogScan { get; set; } = nameof(LogScanOutcome.NotAttempted);
        public string? CollectorLogScanNote { get; set; }
    }

    public sealed class Service
    {
        public int VerificationId { get; set; }
        public int Seq { get; set; }
        public string ServiceName { get; set; } = string.Empty;
        public string? OtelServiceName { get; set; }
        public bool HasTraces { get; set; }
        public bool HasMetrics { get; set; }
        public bool HasLogs { get; set; }
        public bool FoundInCluster { get; set; }
        public string? K8sServiceName { get; set; }
        public string? OtelEndpoint { get; set; }
        public string? K8sOtelServiceName { get; set; }
        public bool OtelEndpointConfigured { get; set; }
        public bool? EmittingTraces { get; set; }
        public bool? EmittingMetrics { get; set; }
        public bool? EmittingLogs { get; set; }
        public DateTime? TracesConfirmedAt { get; set; }
        public DateTime? MetricsConfirmedAt { get; set; }
        public DateTime? LogsConfirmedAt { get; set; }
        public long? TracesCount { get; set; }
        public long? MetricsCount { get; set; }
        public long? LogsCount { get; set; }
    }

    /// <summary>An issue of the service at position <see cref="ServiceSeq"/> in the run.</summary>
    public sealed class ServiceIssue
    {
        public int VerificationId { get; set; }
        public int ServiceSeq { get; set; }
        public int Seq { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>An exporter, issue or log error of the collector, by <see cref="Kind"/>.</summary>
    public sealed class CollectorItem
    {
        public int VerificationId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public int Seq { get; set; }
        public string Detail { get; set; } = string.Empty;
    }

    public static Run ToRun(int applicationId, int clusterId, ClusterVerificationResult result) => new()
    {
        ApplicationId = applicationId,
        ClusterId = clusterId,
        VerifiedAt = result.ScanAt,
        Success = result.Success,
        ErrorMessage = result.ErrorMessage,
        CollectorReachable = result.Collector.Reachable,
        CollectorReceivingTraces = result.Collector.ReceivingTraces,
        CollectorReceivingMetrics = result.Collector.ReceivingMetrics,
        CollectorReceivingLogs = result.Collector.ReceivingLogs,
        CollectorMetricsEndpointUnavailable = result.Collector.MetricsEndpointUnavailable,
        CollectorCountConnectorEndpointUnavailable = result.Collector.CountConnectorEndpointUnavailable,
        CollectorLogScan = result.Collector.LogScan.ToString(),
        CollectorLogScanNote = result.Collector.LogScanNote
    };

    public static IEnumerable<Service> ToServices(int verificationId, ClusterVerificationResult result) =>
        result.Services.Select((s, i) => new Service
        {
            VerificationId = verificationId,
            Seq = i,
            ServiceName = s.ServiceName,
            OtelServiceName = s.OtelServiceName,
            HasTraces = s.HasTraces,
            HasMetrics = s.HasMetrics,
            HasLogs = s.HasLogs,
            FoundInCluster = s.FoundInCluster,
            K8sServiceName = s.K8sServiceName,
            OtelEndpoint = s.OtelEndpoint,
            K8sOtelServiceName = s.K8sOtelServiceName,
            OtelEndpointConfigured = s.OtelEndpointConfigured,
            EmittingTraces = s.EmittingTraces,
            EmittingMetrics = s.EmittingMetrics,
            EmittingLogs = s.EmittingLogs,
            TracesConfirmedAt = s.TracesConfirmedAt,
            MetricsConfirmedAt = s.MetricsConfirmedAt,
            LogsConfirmedAt = s.LogsConfirmedAt,
            TracesCount = s.TracesCount,
            MetricsCount = s.MetricsCount,
            LogsCount = s.LogsCount
        });

    public static IEnumerable<ServiceIssue> ToServiceIssues(int verificationId, ClusterVerificationResult result) =>
        result.Services.SelectMany((s, serviceSeq) => s.Issues.Select((message, i) => new ServiceIssue
        {
            VerificationId = verificationId, ServiceSeq = serviceSeq, Seq = i, Message = message
        }));

    public static IEnumerable<CollectorItem> ToCollectorItems(int verificationId, ClusterVerificationResult result)
    {
        return Items(Exporter, result.Collector.Exporters)
            .Concat(Items(Issue, result.Collector.Issues))
            .Concat(Items(LogError, result.Collector.LogErrors));

        IEnumerable<CollectorItem> Items(string kind, List<string> details) =>
            details.Select((detail, i) => new CollectorItem { VerificationId = verificationId, Kind = kind, Seq = i, Detail = detail });
    }

    public static Verification ToVerification(
        Run run, IEnumerable<Service> services, IEnumerable<ServiceIssue> issues, IEnumerable<CollectorItem> items)
    {
        var issuesByService = issues.ToLookup(i => i.ServiceSeq);
        var itemsByKind = items.ToLookup(i => i.Kind);
        List<string> Details(string kind) => itemsByKind[kind].OrderBy(i => i.Seq).Select(i => i.Detail).ToList();

        return new Verification
        {
            Id = run.Id,
            ApplicationId = run.ApplicationId,
            ClusterId = run.ClusterId,
            VerifiedAt = run.VerifiedAt,
            Success = run.Success,
            Result = new ClusterVerificationResult
            {
                Success = run.Success,
                ErrorMessage = run.ErrorMessage,
                ScanAt = Utc(run.VerifiedAt),
                Services = services.OrderBy(s => s.Seq).Select(s => new ServiceVerificationStatus
                {
                    ServiceName = s.ServiceName,
                    OtelServiceName = s.OtelServiceName,
                    HasTraces = s.HasTraces,
                    HasMetrics = s.HasMetrics,
                    HasLogs = s.HasLogs,
                    FoundInCluster = s.FoundInCluster,
                    K8sServiceName = s.K8sServiceName,
                    OtelEndpoint = s.OtelEndpoint,
                    K8sOtelServiceName = s.K8sOtelServiceName,
                    OtelEndpointConfigured = s.OtelEndpointConfigured,
                    EmittingTraces = s.EmittingTraces,
                    EmittingMetrics = s.EmittingMetrics,
                    EmittingLogs = s.EmittingLogs,
                    TracesConfirmedAt = Utc(s.TracesConfirmedAt),
                    MetricsConfirmedAt = Utc(s.MetricsConfirmedAt),
                    LogsConfirmedAt = Utc(s.LogsConfirmedAt),
                    TracesCount = s.TracesCount,
                    MetricsCount = s.MetricsCount,
                    LogsCount = s.LogsCount,
                    Issues = issuesByService[s.Seq].OrderBy(i => i.Seq).Select(i => i.Message).ToList()
                }).ToList(),
                Collector = new CollectorStatus
                {
                    Reachable = run.CollectorReachable,
                    ReceivingTraces = run.CollectorReceivingTraces,
                    ReceivingMetrics = run.CollectorReceivingMetrics,
                    ReceivingLogs = run.CollectorReceivingLogs,
                    MetricsEndpointUnavailable = run.CollectorMetricsEndpointUnavailable,
                    CountConnectorEndpointUnavailable = run.CollectorCountConnectorEndpointUnavailable,
                    // The column's CHECK constraint allows only the enum's names.
                    LogScan = Enum.Parse<LogScanOutcome>(run.CollectorLogScan),
                    LogScanNote = run.CollectorLogScanNote,
                    Exporters = Details(Exporter),
                    Issues = Details(Issue),
                    LogErrors = Details(LogError)
                }
            }
        };
    }

    /// <summary>
    /// Parameters for one row, with each date converted by <paramref name="date"/>: the providers
    /// store dates differently (ISO-8601 text in SQLite, datetime2 in SQL Server).
    /// </summary>
    public static DynamicParameters ToParameters(object row, Func<DateTime?, (object? Value, DbType Type)> date)
    {
        var parameters = new DynamicParameters();
        foreach (var property in row.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var value = property.GetValue(row);
            if (property.PropertyType == typeof(DateTime) || property.PropertyType == typeof(DateTime?))
            {
                var (converted, type) = date((DateTime?)value);
                parameters.Add(property.Name, converted, type);
            }
            else
            {
                parameters.Add(property.Name, value);
            }
        }
        return parameters;
    }

    /// <summary>
    /// Stored dates are UTC. SQL Server returns them as Unspecified and SQLite parses its "Z"
    /// suffix into local time, so both are brought back to Kind=Utc.
    /// </summary>
    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();

    private static DateTime? Utc(DateTime? value) => value is null ? null : Utc(value.Value);
}
