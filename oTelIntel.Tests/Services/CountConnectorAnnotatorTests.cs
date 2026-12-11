using FluentAssertions;
using oTelIntel.Models;
using oTelIntel.Services;

namespace oTelIntel.Tests.Services;

/// <summary>
/// Tests for <see cref="CountConnectorAnnotator"/>.
///
/// Metric text samples are taken directly from the live cluster output:
///   kubectl get --raw "/api/v1/namespaces/otel-demo/services/otel-collector:8889/proxy/metrics"
/// This ensures the parser handles the real format, not a synthetic approximation.
/// </summary>
public class CountConnectorAnnotatorTests
{
    private readonly CountConnectorAnnotator _sut = new();
    private readonly PrometheusTextParser    _parser = new();

    // ---------------------------------------------------------------------------
    // ExtractServiceName — label format: "{namespace}/{service-name}"
    // ---------------------------------------------------------------------------

    [Theory]
    [InlineData("otel-demo/cart",            "cart")]
    [InlineData("otel-demo/checkout",        "checkout")]
    [InlineData("otel-demo/frontend",        "frontend")]
    [InlineData("otel-demo/ad",              "ad")]
    [InlineData("production/payment-service","payment-service")]
    public void ExtractServiceName_WithNamespacePrefix_ReturnsPartAfterSlash(string job, string expected)
    {
        CountConnectorAnnotator.ExtractServiceName(job).Should().Be(expected);
    }

    [Fact]
    public void ExtractServiceName_WithNoSlash_ReturnsWholeValue()
    {
        CountConnectorAnnotator.ExtractServiceName("cart").Should().Be("cart");
    }

    [Fact]
    public void ExtractServiceName_WithEmptyString_ReturnsEmpty()
    {
        CountConnectorAnnotator.ExtractServiceName(string.Empty).Should().BeEmpty();
    }

    [Fact]
    public void ExtractServiceName_WithTrailingSlash_ReturnsEmpty()
    {
        // Edge case: "otel-demo/" — service name portion is empty
        CountConnectorAnnotator.ExtractServiceName("otel-demo/").Should().BeEmpty();
    }

    [Fact]
    public void ExtractServiceName_WithMultipleSlashes_ReturnsLastSegment()
    {
        CountConnectorAnnotator.ExtractServiceName("ns/sub/cart").Should().Be("cart");
    }

    // ---------------------------------------------------------------------------
    // Annotate — single scrape, basic cases
    // ---------------------------------------------------------------------------

    [Fact]
    public void Annotate_WhenServiceHasNonZeroSpans_SetsEmittingTracesTrue()
    {
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart",service_name="cart"} 12345
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([[samples[0]]], services);

        services[0].EmittingTraces.Should().BeTrue();
    }

    [Fact]
    public void Annotate_WhenServiceHasNonZeroLogRecords_SetsEmittingLogsTrue()
    {
        var samples = _parser.Parse("""
            log_record_count_total{job="otel-demo/cart",service_name="cart"} 4321
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([[samples[0]]], services);

        services[0].EmittingLogs.Should().BeTrue();
    }

    [Fact]
    public void Annotate_WhenMetricValueIsZero_SetsEmittingFalse()
    {
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart"} 0
            log_record_count_total{job="otel-demo/cart"} 0
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeFalse();
        services[0].EmittingLogs.Should().BeFalse();
    }

    [Fact]
    public void Annotate_WhenServiceNotPresentInMetrics_SetsEmittingFalse()
    {
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/checkout"} 500
            log_record_count_total{job="otel-demo/checkout"} 200
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }   // cart not in metrics
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeFalse();
        services[0].EmittingLogs.Should().BeFalse();
    }

    [Fact]
    public void Annotate_WhenNoScrapes_LeavesEmittingUndetermined()
    {
        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([], services);

        services[0].EmittingTraces.Should().BeNull();
        services[0].EmittingMetrics.Should().BeNull();
        services[0].EmittingLogs.Should().BeNull();
    }

    [Fact]
    public void Annotate_WithConfiguredLogRecordsMetricName_SetsEmittingLogsTrue()
    {
        // helm/otel-demo/values.aks-agent-dev.yaml renames the logs counter to otelcol.service.logrecords
        var samples = _parser.Parse("""
            otelcol_service_logrecords_total{job="otel-demo/cart",service_name="cart"} 42
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingLogs.Should().BeTrue();
    }

    [Theory]
    [InlineData("otelcol_service_spans")]
    [InlineData("trace_span_count_total")]
    [InlineData("trace_span_count")]
    public void Annotate_WithAlternativeSpanCounterNames_SetsEmittingTracesTrue(string metricName)
    {
        // Connector default names, and names without the _total suffix (add_metric_suffixes: false)
        var samples = _parser.Parse($$"""
            {{metricName}}{job="otel-demo/cart"} 5
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeTrue();
    }

    // ---------------------------------------------------------------------------
    // Annotate — service name matching priority
    // ---------------------------------------------------------------------------

    [Fact]
    public void Annotate_MatchesOnOtelServiceName_WhenItDiffersFromServiceName()
    {
        // Code analysis found service "Cart" but OTEL_SERVICE_NAME is "oteldemo/cart"
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/oteldemo/cart"} 100
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "Cart", OtelServiceName = "oteldemo/cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeTrue();
    }

    [Fact]
    public void Annotate_MatchesOnK8sOtelServiceName_WhenSourceCodeNameDoesNotMatch()
    {
        // Pod has OTEL_SERVICE_NAME=cartservice which appears in the job label
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cartservice"} 77
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart", K8sOtelServiceName = "cartservice" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeTrue();
    }

    [Fact]
    public void Annotate_MatchingIsCaseInsensitive()
    {
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/Cart"} 10
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeTrue();
    }

    // ---------------------------------------------------------------------------
    // Annotate — multiple scrape attempts (union semantics)
    // ---------------------------------------------------------------------------

    [Fact]
    public void Annotate_ServiceSeenInSecondScrapeOnly_IsStillMarkedEmitting()
    {
        // Scrape 1: only checkout present
        var scrape1 = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/checkout"} 500
            """);

        // Scrape 2: cart appears (had no traffic during scrape 1 window)
        var scrape2 = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart"} 12
            otelcol_service_spans_total{job="otel-demo/checkout"} 512
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" },
            new() { ServiceName = "checkout" }
        };

        _sut.Annotate([scrape1, scrape2], services);

        services.Single(s => s.ServiceName == "cart").EmittingTraces.Should().BeTrue();
        services.Single(s => s.ServiceName == "checkout").EmittingTraces.Should().BeTrue();
    }

    [Fact]
    public void Annotate_ServiceNeverSeenAcrossAllScrapes_IsMarkedNotEmitting()
    {
        var scrape1 = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/checkout"} 500
            """);
        var scrape2 = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/checkout"} 512
            """);
        var scrape3 = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/checkout"} 530
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }   // never appears
        };

        _sut.Annotate([scrape1, scrape2, scrape3], services);

        services[0].EmittingTraces.Should().BeFalse();
    }

    // ---------------------------------------------------------------------------
    // Annotate — multiple services in one scrape
    // ---------------------------------------------------------------------------

    [Fact]
    public void Annotate_MultipleServicesInOneScrape_EachAnnotatedIndependently()
    {
        // Real-world-style metric block with several otel-demo services
        var raw = """
            # HELP otelcol_service_spans_total Spans received per service
            # TYPE otelcol_service_spans_total counter
            otelcol_service_spans_total{job="otel-demo/cart",service_name="cart"} 1234
            otelcol_service_spans_total{job="otel-demo/checkout",service_name="checkout"} 567
            otelcol_service_spans_total{job="otel-demo/ad",service_name="ad"} 0
            # HELP log_record_count_total Log records received per service
            # TYPE log_record_count_total counter
            log_record_count_total{job="otel-demo/cart",service_name="cart"} 89
            log_record_count_total{job="otel-demo/checkout",service_name="checkout"} 0
            """;

        var samples = _parser.Parse(raw);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" },
            new() { ServiceName = "checkout" },
            new() { ServiceName = "ad" },
            new() { ServiceName = "email" }   // not in metrics at all
        };

        _sut.Annotate([samples], services);

        var cart     = services.Single(s => s.ServiceName == "cart");
        var checkout = services.Single(s => s.ServiceName == "checkout");
        var ad       = services.Single(s => s.ServiceName == "ad");
        var email    = services.Single(s => s.ServiceName == "email");

        cart.EmittingTraces.Should().BeTrue();
        cart.EmittingLogs.Should().BeTrue();

        checkout.EmittingTraces.Should().BeTrue();
        checkout.EmittingLogs.Should().BeFalse();   // zero log count

        ad.EmittingTraces.Should().BeFalse();        // zero span count
        ad.EmittingLogs.Should().BeFalse();          // not in log metrics

        email.EmittingTraces.Should().BeFalse();
        email.EmittingLogs.Should().BeFalse();
    }

    // ---------------------------------------------------------------------------
    // Annotate — metric data points (EmittingMetrics)
    // ---------------------------------------------------------------------------

    [Fact]
    public void Annotate_WhenServiceHasNonZeroDatapoints_SetsEmittingMetricsTrue()
    {
        var samples = _parser.Parse("""
            otelcol_service_datapoints_total{job="otel-demo/cart",service_name="cart"} 3422
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingMetrics.Should().BeTrue();
    }

    [Fact]
    public void Annotate_WithDefaultDatapointCounterName_SetsEmittingMetricsTrue()
    {
        var samples = _parser.Parse("""
            metric_datapoint_count_total{job="otel-demo/cart"} 10
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingMetrics.Should().BeTrue();
    }

    [Fact]
    public void Annotate_ApplicationMetricWithoutDatapointCounter_LeavesEmittingMetricsUndetermined()
    {
        // Application metric samples are not evidence on their own — only the Count Connector
        // datapoints counter is. With no counter present, metrics emission cannot be determined.
        var samples = _parser.Parse("""
            app_cart_add_item_latency_seconds_bucket{job="otel-demo/cart",otel_scope_name="OpenTelemetry.Demo.Cart",le="0.005"} 3422
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingMetrics.Should().BeNull();
    }

    [Fact]
    public void Annotate_SpanmetricsSampleForTraceOnlyService_DoesNotSetEmittingMetrics()
    {
        // Regression: spanmetrics output carries the service's own job label, which previously
        // marked every trace-emitting service as also emitting metrics.
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart"} 500
            traces_span_metrics_calls_total{job="otel-demo/cart",otel_scope_name="spanmetricsconnector"} 500
            otelcol_service_datapoints_total{job="otel-demo/checkout"} 50
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeTrue();
        services[0].EmittingMetrics.Should().BeFalse();
    }

    [Fact]
    public void Annotate_DatapointsWithZeroValue_SetsEmittingMetricsFalse()
    {
        var samples = _parser.Parse("""
            otelcol_service_datapoints_total{job="otel-demo/cart"} 0
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingMetrics.Should().BeFalse();
    }

    [Fact]
    public void Annotate_AllThreeSignals_SetIndependently()
    {
        var raw = """
            otelcol_service_spans_total{job="otel-demo/cart",otel_scope_name="github.com/open-telemetry/opentelemetry-collector-contrib/connector/countconnector"} 1234
            otelcol_service_datapoints_total{job="otel-demo/cart",otel_scope_name="github.com/open-telemetry/opentelemetry-collector-contrib/connector/countconnector"} 3422
            otelcol_service_logrecords_total{job="otel-demo/cart",otel_scope_name="github.com/open-telemetry/opentelemetry-collector-contrib/connector/countconnector"} 89
            """;
        var samples = _parser.Parse(raw);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeTrue();
        services[0].EmittingMetrics.Should().BeTrue();
        services[0].EmittingLogs.Should().BeTrue();
    }

    // ---------------------------------------------------------------------------
    // Annotate — counter coverage
    // ---------------------------------------------------------------------------

    [Fact]
    public void Annotate_ReturnsCoverageOfCounterFamiliesPresent()
    {
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart"} 1
            otelcol_service_logrecords_total{job="otel-demo/cart"} 0
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        var coverage = _sut.Annotate([samples], services);

        coverage.Should().Be(new CountConnectorCoverage(TracesCounted: true, MetricsCounted: false, LogsCounted: true));
    }

    [Fact]
    public void Annotate_WhenCounterFamilyAbsent_LeavesOnlyThatSignalUndetermined()
    {
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart"} 1
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        _sut.Annotate([samples], services);

        services[0].EmittingTraces.Should().BeTrue();
        services[0].EmittingMetrics.Should().BeNull();
        services[0].EmittingLogs.Should().BeNull();
    }

    // ---------------------------------------------------------------------------
    // Annotate — samples without job label are ignored
    // ---------------------------------------------------------------------------

    [Fact]
    public void Annotate_SamplesWithoutJobLabel_AreIgnored()
    {
        // A metric with no job label — should not cause a match or an exception
        var samples = _parser.Parse("""
            otelcol_service_spans_total{service_name="cart"} 100
            """);

        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "cart" }
        };

        var act = () => _sut.Annotate([samples], services);

        act.Should().NotThrow();
        services[0].EmittingTraces.Should().BeFalse();
    }

    // ---------------------------------------------------------------------------
    // Annotate — counts: largest single-scrape total, never summed across scrapes
    // ---------------------------------------------------------------------------

    [Fact]
    public void Annotate_WithOneScrape_StoresEachSignalsCount()
    {
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart"} 12345
            otelcol_service_datapoints_total{job="otel-demo/cart"} 678
            otelcol_service_logrecords_total{job="otel-demo/cart"} 90
            """);
        var services = new List<ServiceVerificationStatus> { new() { ServiceName = "cart" } };

        _sut.Annotate([samples], services);

        services[0].TracesCount.Should().Be(12345);
        services[0].MetricsCount.Should().Be(678);
        services[0].LogsCount.Should().Be(90);
    }

    [Fact]
    public void Annotate_WithSeveralSeriesForOneServiceInAScrape_SumsThem()
    {
        // One series per pod: together they are the service's batch in this scrape.
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart",service_instance_id="pod-a"} 100
            otelcol_service_spans_total{job="otel-demo/cart",service_instance_id="pod-b"} 250
            """);
        var services = new List<ServiceVerificationStatus> { new() { ServiceName = "cart" } };

        _sut.Annotate([samples], services);

        services[0].TracesCount.Should().Be(350);
    }

    [Fact]
    public void Annotate_AcrossScrapes_KeepsLargestSingleScrapeTotal_NotTheSum()
    {
        // The exporter holds the latest batch until another replaces it, so the same 200 can be
        // seen by every scrape. Summing would report 700.
        var first  = _parser.Parse("""otelcol_service_spans_total{job="otel-demo/cart"} 200""");
        var second = _parser.Parse("""otelcol_service_spans_total{job="otel-demo/cart"} 300""");
        var third  = _parser.Parse("""otelcol_service_spans_total{job="otel-demo/cart"} 200""");
        var services = new List<ServiceVerificationStatus> { new() { ServiceName = "cart" } };

        _sut.Annotate([first, second, third], services);

        services[0].TracesCount.Should().Be(300);
    }

    [Fact]
    public void Annotate_AcrossScrapes_ComparesPerScrapeTotalsNotSingleSeries()
    {
        // Scrape 1: two pods totalling 150. Scrape 2: one pod with 120. The largest batch seen is 150.
        var first = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart",service_instance_id="pod-a"} 100
            otelcol_service_spans_total{job="otel-demo/cart",service_instance_id="pod-b"} 50
            """);
        var second = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/cart",service_instance_id="pod-a"} 120
            """);
        var services = new List<ServiceVerificationStatus> { new() { ServiceName = "cart" } };

        _sut.Annotate([first, second], services);

        services[0].TracesCount.Should().Be(150);
    }

    [Fact]
    public void Annotate_WhenCounterPresentButServiceAbsent_SetsCountZero()
    {
        var samples = _parser.Parse("""otelcol_service_spans_total{job="otel-demo/checkout"} 500""");
        var services = new List<ServiceVerificationStatus> { new() { ServiceName = "cart" } };

        _sut.Annotate([samples], services);

        services[0].TracesCount.Should().Be(0);
    }

    [Fact]
    public void Annotate_WhenCounterFamilyAbsent_LeavesCountNull()
    {
        var samples = _parser.Parse("""otelcol_service_spans_total{job="otel-demo/cart"} 500""");
        var services = new List<ServiceVerificationStatus> { new() { ServiceName = "cart" } };

        _sut.Annotate([samples], services);

        services[0].MetricsCount.Should().BeNull();
        services[0].LogsCount.Should().BeNull();
    }

    [Fact]
    public void Annotate_WhenCountsExistUnderSeveralCandidateNames_UsesLargest()
    {
        var samples = _parser.Parse("""
            otelcol_service_spans_total{job="otel-demo/checkout-api"} 40
            otelcol_service_spans_total{job="otel-demo/api"} 75
            """);
        var services = new List<ServiceVerificationStatus>
        {
            new() { ServiceName = "api", OtelServiceName = "checkout-api" }
        };

        _sut.Annotate([samples], services);

        services[0].TracesCount.Should().Be(75);
        services[0].EmittingTraces.Should().BeTrue();
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-5)]
    public void Annotate_WithValueThatIsNotACount_IgnoresIt(double value)
    {
        var job = new Dictionary<string, string> { ["job"] = "otel-demo/cart" };
        IReadOnlyList<PrometheusMetricSample> samples =
        [
            new("otelcol_service_spans_total", job, 10),
            new("otelcol_service_spans_total", job, value)
        ];
        var services = new List<ServiceVerificationStatus> { new() { ServiceName = "cart" } };

        _sut.Annotate([samples], services);

        services[0].TracesCount.Should().Be(10);
    }

    [Fact]
    public void Annotate_WithCountAboveInt32Range_KeepsFullValue()
    {
        var samples = _parser.Parse("""otelcol_service_spans_total{job="otel-demo/cart"} 5000000000""");
        var services = new List<ServiceVerificationStatus> { new() { ServiceName = "cart" } };

        _sut.Annotate([samples], services);

        services[0].TracesCount.Should().Be(5_000_000_000L);
    }
}
