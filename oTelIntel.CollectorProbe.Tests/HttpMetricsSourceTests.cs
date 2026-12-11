using System.Net;
using FluentAssertions;
using oTelIntel.CollectorProbe.Core;

namespace oTelIntel.CollectorProbe.Tests;

public class HttpMetricsSourceTests
{
    private static readonly Uri Endpoint = new("http://collector:8889/metrics");

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            send(request, ct);
    }

    private static HttpMetricsSource Sut(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
        TimeSpan? timeout = null) =>
        new(new HttpClient(new StubHandler(send)) { Timeout = timeout ?? TimeSpan.FromSeconds(5) });

    [Fact]
    public async Task FetchAsync_WithOkResponse_ReturnsBody()
    {
        var sut = Sut((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("metric 1")
        }));

        var result = await sut.FetchAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("metric 1");
    }

    [Fact]
    public async Task FetchAsync_WithErrorStatus_ReturnsFailureWithStatusCode()
    {
        var sut = Sut((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

        var result = await sut.FetchAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("503");
    }

    [Fact]
    public async Task FetchAsync_WhenConnectionRefused_ReturnsFailure()
    {
        var sut = Sut((_, _) => throw new HttpRequestException("connection refused"));

        var result = await sut.FetchAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("connection refused");
    }

    [Fact]
    public async Task FetchAsync_WhenRequestTimesOut_ReturnsTimeoutFailure()
    {
        var sut = Sut(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, timeout: TimeSpan.FromMilliseconds(50));

        var result = await sut.FetchAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("Timed out");
    }

    [Fact]
    public async Task FetchAsync_WhenCallerCancels_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var sut = Sut(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var act = () => sut.FetchAsync(Endpoint, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
