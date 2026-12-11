namespace oTelIntel.Services;

/// <summary>
/// Which Count Connector counter families were present in at least one scrape.
/// A family that is absent means emission for that signal cannot be determined — either no
/// service has sent that signal within the exporter's expiration window, or the collector is
/// not configured to count it.
/// </summary>
public record CountConnectorCoverage(bool TracesCounted, bool MetricsCounted, bool LogsCounted);

/// <summary>
/// Extracts per-service trace, metric, and log emission from the Count Connector counters
/// exposed on the collector's Prometheus exporter and annotates
/// <see cref="Models.ServiceVerificationStatus"/> records accordingly.
///
/// Only Count Connector counters are considered — one per signal, each keyed by the
/// originating service. Other samples on the same endpoint (application metrics, spanmetrics,
/// hostmetrics, etc.) are ignored: they are not reliable evidence that a given service sent
/// a given signal.
///
/// Both the names configured in <c>helm/otel-demo/values.aks-agent-dev.yaml</c> and the connector's default names
/// are accepted, with or without the Prometheus <c>_total</c> suffix.
///
/// Separated from <see cref="ClusterVerificationService"/> so the label-extraction and
/// service-matching logic can be unit-tested without a Kubernetes connection.
/// </summary>
public class CountConnectorAnnotator
{
    private static readonly HashSet<string> SpansMetrics = WithAndWithoutTotal(
        "otelcol_service_spans",          // configured: otelcol.service.spans
        "trace_span_count");              // connector default: trace.span.count

    private static readonly HashSet<string> DatapointsMetrics = WithAndWithoutTotal(
        "otelcol_service_datapoints",     // configured: otelcol.service.datapoints
        "metric_datapoint_count");        // connector default: metric.datapoint.count

    private static readonly HashSet<string> LogRecordsMetrics = WithAndWithoutTotal(
        "otelcol_service_logrecords",     // configured: otelcol.service.logrecords
        "log_record_count");              // connector default: log.record.count

    /// <summary>
    /// Annotates each service with whether the collector received spans, metric data points,
    /// and/or log records from it, and how many, across one or more Prometheus scrape results.
    ///
    /// Each counter's value is the size of the latest batch the exporter holds, and that value
    /// stays put between scrapes until a new batch replaces it. So within a scrape a service's
    /// series (one per pod or instance) are summed, and across scrapes the largest total is kept.
    /// Summing across scrapes would count a batch once per scrape that saw it.
    ///
    /// A service is emitting a signal when its count is above zero. Signals whose counter family
    /// is absent from every scrape are left as <c>null</c> (not determined) rather than
    /// <c>false</c>/0.
    /// </summary>
    /// <param name="scrapes">One entry per scrape attempt — each is the parsed sample list from a single scrape.</param>
    /// <param name="services">Services to annotate. The Emitting and Count properties are set on each.</param>
    /// <returns>Which counter families were found, so the caller can report missing configuration.</returns>
    public CountConnectorCoverage Annotate(
        IReadOnlyList<IReadOnlyList<PrometheusMetricSample>> scrapes,
        IList<Models.ServiceVerificationStatus> services)
    {
        // Largest single-scrape total per service, per signal
        var tracesMax  = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var metricsMax = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var logsMax    = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        bool tracesCounted = false, metricsCounted = false, logsCounted = false;

        foreach (var samples in scrapes)
        {
            var tracesScrape  = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var metricsScrape = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var logsScrape    = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            foreach (var sample in samples)
            {
                Dictionary<string, long> target;
                if (SpansMetrics.Contains(sample.MetricName))
                {
                    tracesCounted = true;
                    target = tracesScrape;
                }
                else if (DatapointsMetrics.Contains(sample.MetricName))
                {
                    metricsCounted = true;
                    target = metricsScrape;
                }
                else if (LogRecordsMetrics.Contains(sample.MetricName))
                {
                    logsCounted = true;
                    target = logsScrape;
                }
                else
                {
                    continue;
                }

                // Counts are whole and non-negative. NaN, infinities and negatives are not counts.
                if (!double.IsFinite(sample.Value) || sample.Value <= 0) continue;
                if (!sample.Labels.TryGetValue("job", out var job)) continue;

                var serviceName = ExtractServiceName(job);
                if (string.IsNullOrEmpty(serviceName)) continue;

                var count = sample.Value >= long.MaxValue ? long.MaxValue : (long)sample.Value;
                target[serviceName] = SaturatingAdd(target.GetValueOrDefault(serviceName), count);
            }

            KeepLargest(tracesMax,  tracesScrape);
            KeepLargest(metricsMax, metricsScrape);
            KeepLargest(logsMax,    logsScrape);
        }

        foreach (var svc in services)
        {
            // Candidates: OtelServiceName from code analysis, OtelServiceName read from the
            // running pod, then the source-code service name. The largest count among them is
            // used, so any candidate with a count above zero makes the service emitting.
            var candidates = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(svc.OtelServiceName))    candidates.Add(svc.OtelServiceName);
            if (!string.IsNullOrWhiteSpace(svc.K8sOtelServiceName)) candidates.Add(svc.K8sOtelServiceName);
            candidates.Add(svc.ServiceName);

            svc.TracesCount  = tracesCounted  ? candidates.Max(tracesMax.GetValueOrDefault)  : null;
            svc.MetricsCount = metricsCounted ? candidates.Max(metricsMax.GetValueOrDefault) : null;
            svc.LogsCount    = logsCounted    ? candidates.Max(logsMax.GetValueOrDefault)    : null;

            svc.EmittingTraces  = svc.TracesCount  is null ? null : svc.TracesCount  > 0;
            svc.EmittingMetrics = svc.MetricsCount is null ? null : svc.MetricsCount > 0;
            svc.EmittingLogs    = svc.LogsCount    is null ? null : svc.LogsCount    > 0;
        }

        return new CountConnectorCoverage(tracesCounted, metricsCounted, logsCounted);
    }

    private static void KeepLargest(Dictionary<string, long> largest, Dictionary<string, long> scrape)
    {
        foreach (var (service, total) in scrape)
            if (total > largest.GetValueOrDefault(service))
                largest[service] = total;
    }

    private static long SaturatingAdd(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;

    /// <summary>
    /// Extracts the service name from a <c>job</c> label value.
    /// The label format is <c>{namespace}/{service-name}</c> (e.g. <c>otel-demo/cart</c>).
    /// When no slash is present the whole value is returned as-is.
    /// </summary>
    internal static string ExtractServiceName(string jobLabel)
    {
        if (string.IsNullOrEmpty(jobLabel)) return string.Empty;
        var slashIndex = jobLabel.LastIndexOf('/');
        return slashIndex >= 0 ? jobLabel[(slashIndex + 1)..] : jobLabel;
    }

    private static HashSet<string> WithAndWithoutTotal(params string[] baseNames) =>
        new(baseNames.SelectMany(n => new[] { n, n + "_total" }), StringComparer.Ordinal);
}
