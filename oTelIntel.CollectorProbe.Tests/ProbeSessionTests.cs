using FluentAssertions;
using oTelIntel.CollectorProbe.Core;

namespace oTelIntel.CollectorProbe.Tests;

public class ProbeSessionTests
{
    private sealed class ScriptedSource(params Result<string>[] responses) : IMetricsSource
    {
        private int _next;
        public int Calls => _next;

        public Task<Result<string>> FetchAsync(Uri endpoint, CancellationToken cancellationToken) =>
            Task.FromResult(responses[Math.Min(_next++, responses.Length - 1)]);
    }

    // Synchronous progress so assertions don't race Progress<T>'s thread-pool posts.
    private sealed class CollectingProgress : IProgress<ProbeSnapshot>
    {
        public List<ProbeSnapshot> Reports { get; } = [];
        public void Report(ProbeSnapshot value) => Reports.Add(value);
    }

    private readonly List<TimeSpan> _delays = [];

    private ProbeSession Sut(IMetricsSource source) =>
        new(source, (d, _) => { _delays.Add(d); return Task.CompletedTask; });

    private static ProbeOptions Options(int duration = 10, int interval = 5) =>
        ProbeOptions.Create("http://collector:8889/metrics", duration, interval).Value!;

    [Fact]
    public async Task RunAsync_PollsOncePerIntervalPlusInitial_AndDelaysBetween()
    {
        var source = new ScriptedSource(Result<string>.Success(""));

        await Sut(source).RunAsync(Options(10, 5), null, CancellationToken.None);

        source.Calls.Should().Be(3);
        _delays.Should().Equal(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task RunAsync_ReportsSnapshotAfterEveryPoll()
    {
        var progress = new CollectingProgress();

        await Sut(new ScriptedSource(Result<string>.Success(""))).RunAsync(Options(10, 5), progress, CancellationToken.None);

        progress.Reports.Select(r => r.PollsCompleted).Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task RunAsync_CounterRisesAcrossPolls_ReturnsActiveService()
    {
        var source = new ScriptedSource(
            Result<string>.Success("""otelcol_service_logrecords_total{job="otel-demo/cart"} 10"""),
            Result<string>.Success("""otelcol_service_logrecords_total{job="otel-demo/cart"} 12"""));

        var snapshot = await Sut(source).RunAsync(Options(5, 5), null, CancellationToken.None);

        snapshot.Services.Should().ContainSingle().Which.Logs.Should().Be(EmissionStatus.Active);
    }

    [Fact]
    public async Task RunAsync_FailedPoll_IsRecordedAndPollingContinues()
    {
        var source = new ScriptedSource(
            Result<string>.Failure("refused"),
            Result<string>.Success("""otelcol_service_spans_total{job="otel-demo/cart"} 1"""));

        var snapshot = await Sut(source).RunAsync(Options(5, 5), null, CancellationToken.None);

        snapshot.Should().BeEquivalentTo(new { PollsCompleted = 2, PollsSucceeded = 1, LastError = "refused" });
        // The first successful scrape is the baseline, so a series there is Seen, not Active.
        snapshot.Services.Should().ContainSingle().Which.Traces.Should().Be(EmissionStatus.Seen);
    }

    [Fact]
    public async Task RunAsync_WhenCancelledDuringDelay_Throws()
    {
        using var cts = new CancellationTokenSource();
        var source = new ScriptedSource(Result<string>.Success(""));
        var sut = new ProbeSession(source, (_, ct) => { cts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; });

        var act = () => sut.RunAsync(Options(10, 5), null, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        source.Calls.Should().Be(1);
    }
}
