namespace oTelIntel.CollectorProbe.Core;

public enum TelemetrySignal
{
    Traces,
    Metrics,
    Logs
}

/// <summary>
/// Recognises the Count Connector counter families and splits the <c>job</c> label.
/// Accepts both the names configured in <c>helm/otel-demo/values.aks-agent-dev.yaml</c> and the connector's
/// defaults, with or without the Prometheus <c>_total</c> suffix — the same set the main
/// app's <c>CountConnectorAnnotator</c> accepts. Keep the two in step if names change.
/// </summary>
public static class CountConnectorCounters
{
    private static readonly Dictionary<string, TelemetrySignal> SignalByMetricName = Build(
        (TelemetrySignal.Traces,  ["otelcol_service_spans",      "trace_span_count"]),
        (TelemetrySignal.Metrics, ["otelcol_service_datapoints", "metric_datapoint_count"]),
        (TelemetrySignal.Logs,    ["otelcol_service_logrecords", "log_record_count"]));

    public static TelemetrySignal? Classify(string metricName) =>
        SignalByMetricName.TryGetValue(metricName, out var signal) ? signal : null;

    /// <summary>
    /// Splits a <c>job</c> label of the form <c>{service.namespace}/{service.name}</c> at the
    /// last slash. A job with no slash has no namespace.
    /// </summary>
    public static (string Namespace, string ServiceName) SplitJob(string job)
    {
        var slash = job.LastIndexOf('/');
        return slash >= 0 ? (job[..slash], job[(slash + 1)..]) : (string.Empty, job);
    }

    private static Dictionary<string, TelemetrySignal> Build(params (TelemetrySignal Signal, string[] Names)[] families)
    {
        var map = new Dictionary<string, TelemetrySignal>(StringComparer.Ordinal);
        foreach (var (signal, names) in families)
        foreach (var name in names)
        {
            map[name] = signal;
            map[name + "_total"] = signal;
        }
        return map;
    }
}
