using FluentAssertions;
using oTelIntel.ViewModels;

namespace oTelIntel.Tests.ViewModels;

public class BatchCountTextTests
{
    [Fact]
    public void Append_WithCount_AddsLargestBatchWithThousandsSeparator()
    {
        BatchCountText.Append("Confirmed this scan", 12345, "spans")
            .Should().Be("Confirmed this scan — largest batch seen: 12,345 spans");
    }

    [Fact]
    public void Append_WithoutCount_ReturnsTooltipUnchanged()
    {
        BatchCountText.Append("Confirmed this scan", null, "spans").Should().Be("Confirmed this scan");
    }
}
