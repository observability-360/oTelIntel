namespace oTelIntel.CollectorProbe.Core;

public enum EmissionStatus
{
    /// <summary>The counter family for this signal never appeared — the collector isn't counting it.</summary>
    NotDetermined,
    /// <summary>The signal is counted, but nothing was seen from this service.</summary>
    NotSeen,
    /// <summary>A non-zero counter was present, but it never increased during the window.</summary>
    Seen,
    /// <summary>The counter increased during the window — the service is sending now.</summary>
    Active
}

public record ServiceEmission(
    string Job,
    string Namespace,
    string ServiceName,
    EmissionStatus Traces,
    EmissionStatus Metrics,
    EmissionStatus Logs);

public record ProbeSnapshot(
    int PollsCompleted,
    int PollsPlanned,
    int PollsSucceeded,
    string? LastError,
    IReadOnlySet<TelemetrySignal> CountedSignals,
    IReadOnlyList<ServiceEmission> Services);

/// <summary>
/// Accumulates Count Connector scrapes over a probe window and works out, per service and
/// signal, whether the collector has received anything ("Seen") and whether it received
/// anything during the window ("Active").
///
/// "Seen" alone is weak evidence: the Prometheus exporter keeps a series until its
/// metric_expiration elapses, so a non-zero counter can predate the window. "Active" needs
/// the counter to move between scrapes, which only happens if new data arrived.
/// </summary>
public class EmissionTracker
{
    private readonly Dictionary<string, double> _lastValueBySeries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SignalFlags> _flagsByJob = new(StringComparer.Ordinal);
    private readonly HashSet<TelemetrySignal> _countedSignals = [];
    private int _successfulScrapes;
    private string? _lastError;

    public int SuccessfulScrapes => _successfulScrapes;

    public void Observe(IReadOnlyList<PrometheusMetricSample> samples)
    {
        foreach (var sample in samples)
        {
            if (CountConnectorCounters.Classify(sample.MetricName) is not { } signal) continue;
            _countedSignals.Add(signal);

            if (!sample.Labels.TryGetValue("job", out var job) || string.IsNullOrEmpty(job)) continue;

            var seriesKey = SeriesKey(sample);
            var increased = _lastValueBySeries.TryGetValue(seriesKey, out var previous)
                ? IsIncrease(previous, sample.Value)
                // A series that first appears after a successful scrape was created by new data.
                : _successfulScrapes > 0 && sample.Value > 0;
            _lastValueBySeries[seriesKey] = sample.Value;

            if (!_flagsByJob.TryGetValue(job, out var flags))
                _flagsByJob[job] = flags = new SignalFlags();

            if (sample.Value > 0) flags.Seen.Add(signal);
            if (increased)        flags.Active.Add(signal);
        }

        _successfulScrapes++;
    }

    public void RecordFailure(string error) => _lastError = error;

    public ProbeSnapshot Snapshot(int pollsCompleted, int pollsPlanned)
    {
        var services = _flagsByJob
            .Select(kvp =>
            {
                var (ns, name) = CountConnectorCounters.SplitJob(kvp.Key);
                return new ServiceEmission(kvp.Key, ns, name,
                    StatusOf(kvp.Value, TelemetrySignal.Traces),
                    StatusOf(kvp.Value, TelemetrySignal.Metrics),
                    StatusOf(kvp.Value, TelemetrySignal.Logs));
            })
            // Series that only ever reported zero carry no evidence of emission.
            .Where(s => s.Traces is EmissionStatus.Seen or EmissionStatus.Active
                     || s.Metrics is EmissionStatus.Seen or EmissionStatus.Active
                     || s.Logs is EmissionStatus.Seen or EmissionStatus.Active)
            .OrderBy(s => s.Namespace, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.ServiceName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ProbeSnapshot(
            pollsCompleted,
            pollsPlanned,
            _successfulScrapes,
            _lastError,
            new HashSet<TelemetrySignal>(_countedSignals),
            services);
    }

    private EmissionStatus StatusOf(SignalFlags flags, TelemetrySignal signal)
    {
        if (!_countedSignals.Contains(signal)) return EmissionStatus.NotDetermined;
        if (flags.Active.Contains(signal))     return EmissionStatus.Active;
        if (flags.Seen.Contains(signal))       return EmissionStatus.Seen;
        return EmissionStatus.NotSeen;
    }

    // A drop to a non-zero value is a counter reset (collector restart) followed by new data,
    // matching how Prometheus' rate() treats resets.
    private static bool IsIncrease(double previous, double current) =>
        current > previous || (current < previous && current > 0);

    private static string SeriesKey(PrometheusMetricSample sample) =>
        sample.MetricName + "{" +
        string.Join(",", sample.Labels.OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => $"{l.Key}={l.Value}")) +
        "}";

    private sealed class SignalFlags
    {
        public HashSet<TelemetrySignal> Seen { get; } = [];
        public HashSet<TelemetrySignal> Active { get; } = [];
    }
}
