using System.Collections.Concurrent;
using System.Diagnostics;

namespace oTelIntel.Tests;

/// <summary>
/// Captures the spans one test produces. Tests run in parallel and ActivityListeners are global,
/// so each collector starts its own root span and keeps only spans in that trace.
/// </summary>
public sealed class SpanCollector : IDisposable
{
    private static readonly ActivitySource TestSource = new("oTelIntel.Tests");

    private readonly ConcurrentQueue<Activity> _stopped = new();
    private readonly ActivityListener _listener;
    private readonly Activity _root;

    public SpanCollector()
    {
        // Read before the listener is added. Otherwise the first read happens inside ShouldListenTo,
        // while the listener is being added, and the newly created source never gets it.
        var testSource = TestSource;
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is Telemetry.ServiceName || source == testSource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = _stopped.Enqueue
        };
        ActivitySource.AddActivityListener(_listener);
        _root = testSource.StartActivity("test-root")
                ?? throw new InvalidOperationException("The span listener did not attach to the test source.");
    }

    /// <summary>The app's spans in this test's trace, in the order they ended.</summary>
    public IReadOnlyList<Activity> Spans =>
        _stopped.Where(a => a.TraceId == _root.TraceId && a.Source.Name == Telemetry.ServiceName).ToList();

    public Activity Single(string operationName) => Spans.Single(a => a.OperationName == operationName);

    public void Dispose()
    {
        _root.Dispose();
        _listener.Dispose();
    }
}
