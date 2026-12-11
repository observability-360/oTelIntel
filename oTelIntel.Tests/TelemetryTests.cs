using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace oTelIntel.Tests;

public class TelemetryTests
{
    [Theory]
    [InlineData("/css/site.css")]
    [InlineData("/lib/bootstrap/dist/js/bootstrap.bundle.min.js")]
    [InlineData("/favicon.ico")]
    public void IsTracedRequest_ForStaticFile_ReturnsFalse(string path)
    {
        Telemetry.IsTracedRequest(path).Should().BeFalse();
    }

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/healthz/live")]
    [InlineData("/healthz/ready")]
    [InlineData("/HEALTHZ/ready")]
    public void IsTracedRequest_ForHealthProbe_ReturnsFalse(string path)
    {
        Telemetry.IsTracedRequest(path).Should().BeFalse();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Clusters/Edit/3")]
    [InlineData("/Account/Login")]
    [InlineData("/healthzfoo")]
    public void IsTracedRequest_ForPage_ReturnsTrue(string path)
    {
        Telemetry.IsTracedRequest(path).Should().BeTrue();
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("http://otel-collector:4317", true)]
    public void UseOtlpExporter_DependsOnEndpointBeingSet(string? endpoint, bool expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [Telemetry.OtlpEndpointKey] = endpoint })
            .Build();

        Telemetry.UseOtlpExporter(configuration).Should().Be(expected);
    }

    [Theory]
    [InlineData(true,  true,  true)]   // Development: always
    [InlineData(true,  false, true)]
    [InlineData(false, false, true)]   // No OTLP: console is the only output
    [InlineData(false, true,  false)]  // Deployed with OTLP: OTLP only
    public void UseConsoleExporter_InDevelopmentOrWhenOtlpOff(bool isDevelopment, bool useOtlp, bool expected)
    {
        Telemetry.UseConsoleExporter(isDevelopment, useOtlp).Should().Be(expected);
    }

    [Fact]
    public void RecordFailure_MarksSpanAsErrorAndRecordsException()
    {
        using var spans = new SpanCollector();
        var exception = new InvalidOperationException("boom");

        using (var activity = Telemetry.Source.StartActivity("test-op"))
            activity.RecordFailure(exception, "It failed");

        var span = spans.Single("test-op");
        span.Status.Should().Be(ActivityStatusCode.Error);
        span.StatusDescription.Should().Be("It failed");
        span.Events.Should().ContainSingle(e => e.Name == "exception");
    }

    [Fact]
    public void RecordFailure_WithoutDescription_UsesExceptionType()
    {
        using var spans = new SpanCollector();

        using (var activity = Telemetry.Source.StartActivity("test-op"))
            activity.RecordFailure(new TimeoutException());

        spans.Single("test-op").StatusDescription.Should().Be(nameof(TimeoutException));
    }

    [Fact]
    public void RecordFailure_WhenNoSpanIsRecorded_DoesNothing()
    {
        Activity? notRecorded = null;

        var act = () => notRecorded.RecordFailure(new Exception());

        act.Should().NotThrow();
    }
}
