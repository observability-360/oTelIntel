namespace oTelIntel.Models;

public enum LogScanOutcome { NotAttempted, Success, AccessDenied, Unavailable }

public class ClusterVerificationResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public List<ServiceVerificationStatus> Services { get; set; } = new();
    public CollectorStatus Collector { get; set; } = new();
    /// <summary>UTC timestamp when this scan ran. Used by the view to distinguish current-scan confirmations from carried-forward ones.</summary>
    public DateTime ScanAt { get; set; }
}

public class ServiceVerificationStatus
{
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

    /// <summary>Collector received spans from this service (from Count Connector on port 8889). Null = not checked.</summary>
    public bool? EmittingTraces { get; set; }
    /// <summary>Collector received metric data points from this service (from Count Connector on port 8889). Null = not checked.</summary>
    public bool? EmittingMetrics { get; set; }
    /// <summary>Collector received log records from this service (from Count Connector on port 8889). Null = not checked.</summary>
    public bool? EmittingLogs { get; set; }
    /// <summary>UTC time traces emission was last confirmed. Preserved across incremental scans.</summary>
    public DateTime? TracesConfirmedAt { get; set; }
    /// <summary>UTC time metrics emission was last confirmed. Preserved across incremental scans.</summary>
    public DateTime? MetricsConfirmedAt { get; set; }
    /// <summary>UTC time log emission was last confirmed. Preserved across incremental scans.</summary>
    public DateTime? LogsConfirmedAt { get; set; }

    // The Count Connector's value is the size of the latest batch the exporter holds, not a running
    // total, so these are the largest batch seen in one scrape — evidence of emission, not volume.
    // Null = counter family absent (not checked). Carried forward with the matching ConfirmedAt.

    /// <summary>Largest single-scrape span count for this service. Null = not checked.</summary>
    public long? TracesCount { get; set; }
    /// <summary>Largest single-scrape metric data point count for this service. Null = not checked.</summary>
    public long? MetricsCount { get; set; }
    /// <summary>Largest single-scrape log record count for this service. Null = not checked.</summary>
    public long? LogsCount { get; set; }

    public List<string> Issues { get; set; } = new();
}

public class CollectorStatus
{
    public bool Reachable { get; set; }
    public bool ReceivingTraces { get; set; }
    public bool ReceivingMetrics { get; set; }
    public bool ReceivingLogs { get; set; }
    public List<string> Exporters { get; set; } = new();
    public bool HasExporters => Exporters.Count > 0;
    public List<string> Issues { get; set; } = new();

    /// <summary>The collector's internal metrics (otelcol_receiver_accepted_*) could not be scraped on port 8889.</summary>
    public bool MetricsEndpointUnavailable { get; set; }

    /// <summary>No Count Connector scrape succeeded, so per-service emission could not be determined.</summary>
    public bool CountConnectorEndpointUnavailable { get; set; }

    public LogScanOutcome LogScan { get; set; } = LogScanOutcome.NotAttempted;
    public string? LogScanNote { get; set; }
    public List<string> LogErrors { get; set; } = new();
}
