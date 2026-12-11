namespace oTelIntel.CollectorProbe.Core;

/// <summary>
/// Polls the Count Connector endpoint for the configured duration and reports a snapshot
/// after every poll. Cancellation propagates as <see cref="OperationCanceledException"/>;
/// the last reported snapshot remains valid.
/// </summary>
public sealed class ProbeSession(
    IMetricsSource source,
    Func<TimeSpan, CancellationToken, Task> delay)
{
    private readonly PrometheusTextParser _parser = new();

    public ProbeSession(IMetricsSource source) : this(source, Task.Delay) { }

    public async Task<ProbeSnapshot> RunAsync(
        ProbeOptions options,
        IProgress<ProbeSnapshot>? progress,
        CancellationToken cancellationToken)
    {
        var tracker = new EmissionTracker();
        var pollsPlanned = options.PollCount;
        ProbeSnapshot snapshot = tracker.Snapshot(0, pollsPlanned);

        for (var poll = 1; poll <= pollsPlanned; poll++)
        {
            if (poll > 1)
                await delay(options.PollInterval, cancellationToken);

            var result = await source.FetchAsync(options.Endpoint, cancellationToken);
            if (result.IsSuccess)
                tracker.Observe(_parser.Parse(result.Value!));
            else
                tracker.RecordFailure(result.Error!);

            snapshot = tracker.Snapshot(poll, pollsPlanned);
            progress?.Report(snapshot);
        }

        return snapshot;
    }
}
