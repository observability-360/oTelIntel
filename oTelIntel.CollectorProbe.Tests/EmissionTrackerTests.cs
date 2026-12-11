using FluentAssertions;
using oTelIntel.CollectorProbe.Core;

namespace oTelIntel.CollectorProbe.Tests;

public class EmissionTrackerTests
{
    private readonly PrometheusTextParser _parser = new();
    private readonly EmissionTracker _sut = new();

    private void Observe(string text) => _sut.Observe(_parser.Parse(text));

    private ServiceEmission Single(string job) =>
        _sut.Snapshot(1, 1).Services.Should().ContainSingle(s => s.Job == job).Subject;

    [Fact]
    public void Observe_SingleScrapeWithNonZeroCounter_ReportsSeenNotActive()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/cart",service_name="cart"} 12345""");

        Single("otel-demo/cart").Traces.Should().Be(EmissionStatus.Seen);
    }

    [Fact]
    public void Observe_CounterIncreasesBetweenScrapes_ReportsActive()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 100""");
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 150""");

        Single("otel-demo/cart").Traces.Should().Be(EmissionStatus.Active);
    }

    [Fact]
    public void Observe_CounterUnchangedBetweenScrapes_RemainsSeen()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 100""");
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 100""");

        Single("otel-demo/cart").Traces.Should().Be(EmissionStatus.Seen);
    }

    [Fact]
    public void Observe_SeriesAppearsAfterFirstScrape_ReportsActive()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/checkout"} 10""");
        Observe("""
            otelcol_service_spans_total{job="otel-demo/checkout"} 10
            otelcol_service_spans_total{job="otel-demo/cart"} 3
            """);

        Single("otel-demo/cart").Traces.Should().Be(EmissionStatus.Active);
    }

    [Fact]
    public void Observe_CounterResetToNonZero_ReportsActive()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 500""");
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 7""");

        Single("otel-demo/cart").Traces.Should().Be(EmissionStatus.Active);
    }

    [Fact]
    public void Observe_ActiveIsSticky_WhenLaterScrapeShowsNoChange()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 1""");
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 2""");
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 2""");

        Single("otel-demo/cart").Traces.Should().Be(EmissionStatus.Active);
    }

    [Fact]
    public void Observe_OnlyZeroCounters_ServiceIsNotListed()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 0""");
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 0""");

        _sut.Snapshot(2, 2).Services.Should().BeEmpty();
    }

    [Fact]
    public void Observe_SameServiceNameInTwoNamespaces_ReportsSeparately()
    {
        Observe("""
            otelcol_service_spans_total{job="prod/cart"} 5
            otelcol_service_spans_total{job="dev/cart"} 5
            """);

        _sut.Snapshot(1, 1).Services.Select(s => s.Job).Should().BeEquivalentTo("prod/cart", "dev/cart");
    }

    [Fact]
    public void Snapshot_SignalFamilyNeverCounted_ReportsNotDetermined()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 5""");

        var cart = Single("otel-demo/cart");
        cart.Metrics.Should().Be(EmissionStatus.NotDetermined);
        cart.Logs.Should().Be(EmissionStatus.NotDetermined);
    }

    [Fact]
    public void Snapshot_SignalCountedForOtherServiceOnly_ReportsNotSeen()
    {
        Observe("""
            otelcol_service_spans_total{job="otel-demo/cart"} 5
            otelcol_service_logrecords_total{job="otel-demo/checkout"} 9
            """);

        Single("otel-demo/cart").Logs.Should().Be(EmissionStatus.NotSeen);
    }

    [Fact]
    public void Snapshot_ReportsAllThreeSignalsPerService()
    {
        Observe("""
            otelcol_service_spans_total{job="otel-demo/cart"} 1
            otelcol_service_datapoints_total{job="otel-demo/cart"} 1
            otelcol_service_logrecords_total{job="otel-demo/cart"} 1
            """);
        Observe("""
            otelcol_service_spans_total{job="otel-demo/cart"} 2
            otelcol_service_datapoints_total{job="otel-demo/cart"} 1
            otelcol_service_logrecords_total{job="otel-demo/cart"} 3
            """);

        Single("otel-demo/cart").Should().BeEquivalentTo(new
        {
            Namespace = "otel-demo",
            ServiceName = "cart",
            Traces = EmissionStatus.Active,
            Metrics = EmissionStatus.Seen,
            Logs = EmissionStatus.Active
        });
    }

    [Fact]
    public void Observe_IgnoresNonCountConnectorMetricsAndMissingJob()
    {
        Observe("""
            otelcol_receiver_accepted_spans_total{job="otel-demo/cart"} 100
            otelcol_service_spans_total{service_name="cart"} 100
            """);

        var snapshot = _sut.Snapshot(1, 1);
        snapshot.Services.Should().BeEmpty();
        snapshot.CountedSignals.Should().BeEquivalentTo([TelemetrySignal.Traces]);
    }

    [Fact]
    public void Snapshot_RecordsSuccessCountAndLastError()
    {
        Observe("""otelcol_service_spans_total{job="otel-demo/cart"} 1""");
        _sut.RecordFailure("boom");

        var snapshot = _sut.Snapshot(2, 3);
        snapshot.Should().BeEquivalentTo(new { PollsCompleted = 2, PollsPlanned = 3, PollsSucceeded = 1, LastError = "boom" });
    }
}
