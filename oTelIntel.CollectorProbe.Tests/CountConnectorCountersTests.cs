using FluentAssertions;
using oTelIntel.CollectorProbe.Core;

namespace oTelIntel.CollectorProbe.Tests;

public class CountConnectorCountersTests
{
    [Theory]
    [InlineData("otelcol_service_spans",            TelemetrySignal.Traces)]
    [InlineData("otelcol_service_spans_total",      TelemetrySignal.Traces)]
    [InlineData("trace_span_count_total",           TelemetrySignal.Traces)]
    [InlineData("otelcol_service_datapoints_total", TelemetrySignal.Metrics)]
    [InlineData("metric_datapoint_count",           TelemetrySignal.Metrics)]
    [InlineData("otelcol_service_logrecords_total", TelemetrySignal.Logs)]
    [InlineData("log_record_count_total",           TelemetrySignal.Logs)]
    public void Classify_WithCountConnectorName_ReturnsSignal(string metricName, TelemetrySignal expected)
    {
        CountConnectorCounters.Classify(metricName).Should().Be(expected);
    }

    [Theory]
    [InlineData("otelcol_receiver_accepted_spans_total")]
    [InlineData("http_server_duration_count")]
    [InlineData("OTELCOL_SERVICE_SPANS_TOTAL")]
    public void Classify_WithOtherMetric_ReturnsNull(string metricName)
    {
        CountConnectorCounters.Classify(metricName).Should().BeNull();
    }

    [Theory]
    [InlineData("otel-demo/cart",           "otel-demo",         "cart")]
    [InlineData("otel-demo/oteldemo/cart",  "otel-demo/oteldemo", "cart")]
    [InlineData("cart",                     "",                  "cart")]
    public void SplitJob_SplitsAtLastSlash(string job, string expectedNamespace, string expectedService)
    {
        CountConnectorCounters.SplitJob(job).Should().Be((expectedNamespace, expectedService));
    }
}
