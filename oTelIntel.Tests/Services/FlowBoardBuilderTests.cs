using FluentAssertions;
using oTelIntel.Models;
using oTelIntel.Services;
using oTelIntel.ViewModels;

namespace oTelIntel.Tests.Services;

public class FlowBoardBuilderTests
{
    [Theory]
    [InlineData(true,  false, null,  FlowStatus.Flowing)]
    [InlineData(null,  null,  true,  FlowStatus.Flowing)]
    [InlineData(false, false, false, FlowStatus.NoSignal)]
    [InlineData(false, null,  null,  FlowStatus.NoSignal)]
    [InlineData(null,  null,  null,  FlowStatus.NotDetermined)]
    public void StatusOf_MapsSignalsToStatus(bool? traces, bool? metrics, bool? logs, FlowStatus expected)
    {
        FlowBoardBuilder.StatusOf(traces, metrics, logs).Should().Be(expected);
    }

    [Fact]
    public void BuildRows_CopiesPerServiceResultsAndSortsByName()
    {
        var result = new ClusterVerificationResult
        {
            Services =
            [
                new ServiceVerificationStatus { ServiceName = "payments", FoundInCluster = false, EmittingTraces = false },
                new ServiceVerificationStatus { ServiceName = "cart", FoundInCluster = true, EmittingTraces = true, EmittingLogs = false }
            ]
        };

        var rows = FlowBoardBuilder.BuildRows(result);

        rows.Should().Equal(
            new FlowServiceRow("cart", true, true, null, false, FlowStatus.Flowing),
            new FlowServiceRow("payments", false, false, null, null, FlowStatus.NoSignal));
    }
}
