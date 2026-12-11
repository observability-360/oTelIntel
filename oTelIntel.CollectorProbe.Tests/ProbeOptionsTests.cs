using FluentAssertions;
using oTelIntel.CollectorProbe.Core;

namespace oTelIntel.CollectorProbe.Tests;

public class ProbeOptionsTests
{
    [Fact]
    public void Create_WithValidInput_ReturnsOptions()
    {
        var result = ProbeOptions.Create(" http://localhost:8889/metrics ", 60, 5);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Endpoint.Should().Be(new Uri("http://localhost:8889/metrics"));
        result.Value.PollCount.Should().Be(13);
    }

    [Theory]
    [InlineData(10, 3, 4)]   // t = 0, 3, 6, 9
    [InlineData(5, 5, 2)]    // t = 0, 5
    [InlineData(60, 1, 61)]
    public void PollCount_IncludesInitialScrape(int duration, int interval, int expected)
    {
        ProbeOptions.Create("http://h:8889/metrics", duration, interval).Value!.PollCount.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("localhost:8889")]
    [InlineData("ftp://host/metrics")]
    [InlineData("file:///c:/metrics.txt")]
    [InlineData("/metrics")]
    public void Create_WithInvalidEndpoint_ReturnsFailure(string? endpoint)
    {
        ProbeOptions.Create(endpoint, 60, 5).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void Create_WithCredentialsInUrl_ReturnsFailure()
    {
        ProbeOptions.Create("http://user:secret@host:8889/metrics", 60, 5)
            .Error.Should().Contain("credentials");
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(3601, 5)]
    [InlineData(60, 0)]
    [InlineData(60, 61)]
    [InlineData(10, 20)]
    public void Create_WithOutOfRangeTiming_ReturnsFailure(int duration, int interval)
    {
        ProbeOptions.Create("http://host:8889/metrics", duration, interval).IsSuccess.Should().BeFalse();
    }
}
