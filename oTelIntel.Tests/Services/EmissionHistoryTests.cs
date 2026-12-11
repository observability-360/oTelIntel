using FluentAssertions;
using oTelIntel.Models;
using oTelIntel.Services;

namespace oTelIntel.Tests.Services;

public class EmissionHistoryTests
{
    private static readonly DateTime Now = new(2026, 11, 14, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Earlier = Now.AddHours(-2);

    private static ClusterVerificationResult Run(ServiceVerificationStatus service) => new() { Services = [service] };

    [Fact]
    public void Merge_WhenSignalConfirmedThisScan_StampsNowAndKeepsThisScansCount()
    {
        var current = Run(new() { ServiceName = "cart", EmittingTraces = true, TracesCount = 300 });
        var prior   = Run(new() { ServiceName = "cart", EmittingTraces = true, TracesCount = 900, TracesConfirmedAt = Earlier });

        EmissionHistory.Merge(current, prior, Now);

        var svc = current.Services[0];
        svc.TracesConfirmedAt.Should().Be(Now);
        svc.TracesCount.Should().Be(300);
    }

    [Fact]
    public void Merge_WhenSignalNotSeenThisScan_CarriesPriorConfirmationAndCountTogether()
    {
        var current = Run(new() { ServiceName = "cart", EmittingLogs = false, LogsCount = 0 });
        var prior   = Run(new() { ServiceName = "cart", EmittingLogs = true, LogsCount = 42, LogsConfirmedAt = Earlier });

        EmissionHistory.Merge(current, prior, Now);

        var svc = current.Services[0];
        svc.EmittingLogs.Should().BeTrue();
        svc.LogsConfirmedAt.Should().Be(Earlier);
        svc.LogsCount.Should().Be(42);
    }

    [Fact]
    public void Merge_WhenNeitherScanConfirmedSignal_LeavesThisScansCount()
    {
        var current = Run(new() { ServiceName = "cart", EmittingMetrics = false, MetricsCount = 0 });
        var prior   = Run(new() { ServiceName = "cart", EmittingMetrics = false, MetricsCount = 0 });

        EmissionHistory.Merge(current, prior, Now);

        var svc = current.Services[0];
        svc.EmittingMetrics.Should().BeFalse();
        svc.MetricsConfirmedAt.Should().BeNull();
        svc.MetricsCount.Should().Be(0);
    }

    [Fact]
    public void Merge_WithoutPrior_StampsOnlyConfirmedSignals()
    {
        var current = Run(new() { ServiceName = "cart", EmittingTraces = true, EmittingMetrics = false, EmittingLogs = null });

        EmissionHistory.Merge(current, null, Now);

        var svc = current.Services[0];
        svc.TracesConfirmedAt.Should().Be(Now);
        svc.MetricsConfirmedAt.Should().BeNull();
        svc.LogsConfirmedAt.Should().BeNull();
        current.ScanAt.Should().Be(Now);
    }

    [Fact]
    public void Merge_WhenPriorHasNoServiceOfThatName_CarriesNothing()
    {
        var current = Run(new() { ServiceName = "cart", EmittingTraces = false, TracesCount = 0 });
        var prior   = Run(new() { ServiceName = "checkout", EmittingTraces = true, TracesCount = 10, TracesConfirmedAt = Earlier });

        EmissionHistory.Merge(current, prior, Now);

        current.Services[0].EmittingTraces.Should().BeFalse();
        current.Services[0].TracesCount.Should().Be(0);
    }
}
