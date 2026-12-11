using System.Diagnostics;
using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using oTelIntel.Models;
using oTelIntel.Services;

namespace oTelIntel.Tests.Services;

/// <summary>
/// Logging and spans of <see cref="ClusterVerificationService"/> on the paths that need no
/// cluster: an unreadable kubeconfig, an unreachable API server, and the collector config parsers;
/// plus the service proxy scrapes, against a <see cref="FakeKubernetesApiServer"/>.
/// </summary>
public class ClusterVerificationServiceTests
{
    private const string Token = "kubeconfig-token-must-not-be-logged";

    private readonly FakeLogger<ClusterVerificationService> _logger = new();
    private readonly ClusterVerificationService _sut;

    public ClusterVerificationServiceTests() => _sut = new ClusterVerificationService(_logger);

    // Port 1 on loopback: nothing listens, so the connection is refused at once.
    private static string UnreachableKubeconfig() => $"""
        apiVersion: v1
        kind: Config
        clusters:
        - name: unreachable
          cluster:
            server: https://127.0.0.1:1
            insecure-skip-tls-verify: true
        users:
        - name: tester
          user:
            token: {Token}
        contexts:
        - name: ctx
          context:
            cluster: unreachable
            user: tester
        current-context: ctx
        """;

    private static Cluster ClusterWith(string kubeconfig) =>
        new() { Id = 7, Name = "test", Namespace = "otel-demo", KubeConfigContent = kubeconfig };

    private IEnumerable<string> AllLoggedText() =>
        _logger.Collector.GetSnapshot().Select(r => r.Message + " " + r.Exception);

    [Fact]
    public async Task VerifyAsync_WithUnreadableKubeconfig_ReturnsFailureAndLogsErrorWithException()
    {
        var result = await _sut.VerifyAsync(ClusterWith("this: [is not a kubeconfig"), []);

        result.Success.Should().BeFalse();
        _logger.Collector.GetSnapshot().Should().ContainSingle(r =>
            r.Level == LogLevel.Error && r.Exception != null && r.Message.Contains("Failed to load Kubernetes config"));
    }

    [Fact]
    public async Task VerifyAsync_WithUnreadableKubeconfig_MarksVerificationSpanAsError()
    {
        using var spans = new SpanCollector();

        await _sut.VerifyAsync(ClusterWith("this: [is not a kubeconfig"), []);

        var span = spans.Single("ClusterVerification.Verify");
        span.Status.Should().Be(ActivityStatusCode.Error);
        span.Events.Should().Contain(e => e.Name == "exception");
        span.GetTagItem("cluster.id").Should().Be(7);
    }

    [Fact]
    public async Task VerifyAsync_WhenApiServerUnreachable_ReturnsFailureAndLogsError()
    {
        var result = await _sut.VerifyAsync(ClusterWith(UnreachableKubeconfig()), []);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().StartWith("Failed to connect to cluster namespace 'otel-demo'");
        _logger.Collector.GetSnapshot().Should().ContainSingle(r =>
            r.Level == LogLevel.Error && r.Exception != null && r.Message.Contains("Failed to list services in namespace otel-demo"));
    }

    [Fact]
    public async Task VerifyAsync_WhenApiServerUnreachable_MarksVerificationSpanAsError()
    {
        using var spans = new SpanCollector();

        await _sut.VerifyAsync(ClusterWith(UnreachableKubeconfig()), []);

        var span = spans.Single("ClusterVerification.Verify");
        span.Status.Should().Be(ActivityStatusCode.Error);
        span.GetTagItem("verification.success").Should().Be(false);
    }

    [Fact]
    public async Task VerifyAsync_WhenApiServerUnreachable_RecordsFailedK8sCallAsChildSpan()
    {
        using var spans = new SpanCollector();

        await _sut.VerifyAsync(ClusterWith(UnreachableKubeconfig()), []);

        var call = spans.Single("K8s.ListNamespacedService");
        call.Kind.Should().Be(ActivityKind.Client);
        call.Status.Should().Be(ActivityStatusCode.Error);
        call.Events.Should().Contain(e => e.Name == "exception");
        call.GetTagItem("k8s.namespace.name").Should().Be("otel-demo");
        call.ParentSpanId.Should().Be(spans.Single("ClusterVerification.Verify").SpanId);
    }

    [Fact]
    public async Task VerifyAsync_NeverLogsKubeconfigCredentials()
    {
        await _sut.VerifyAsync(ClusterWith(UnreachableKubeconfig()), []);

        AllLoggedText().Should().NotContain(text => text.Contains(Token));
    }

    [Fact]
    public async Task VerifyAsync_LogsStartWithClusterAndServiceCount()
    {
        await _sut.VerifyAsync(ClusterWith("not yaml: ["), [new Service { Name = "cart" }]);

        _logger.Collector.GetSnapshot().Should().Contain(r =>
            r.Level == LogLevel.Information && r.Message == "Verification started for cluster 7, namespace otel-demo, 1 service(s)");
    }

    private static Cluster ClusterOn(FakeKubernetesApiServer server) => new()
    {
        Id = 7,
        Name = "test",
        Namespace = FakeKubernetesApiServer.Namespace,
        CollectorServiceName = FakeKubernetesApiServer.CollectorService,
        KubeConfigContent = server.Kubeconfig(),
        CountConnectorScrapeAttempts = 1
    };

    [Fact]
    public async Task VerifyAsync_WithTokenAuthenticatedCluster_ScrapesMetricsThroughServiceProxy()
    {
        using var server = new FakeKubernetesApiServer(Token);

        var result = await _sut.VerifyAsync(ClusterOn(server), []);

        result.Success.Should().BeTrue();
        result.Collector.MetricsEndpointUnavailable.Should().BeFalse();
        result.Collector.CountConnectorEndpointUnavailable.Should().BeFalse();
        result.Collector.ReceivingTraces.Should().BeTrue();
        server.ProxyRequestCount.Should().Be(2, "the collector metrics and the Count Connector are each scraped once");
    }

    [Fact]
    public async Task VerifyAsync_WhenServiceProxyReturns401_ReportsRejectedCredentialsNotMissingPort()
    {
        using var server = new FakeKubernetesApiServer(Token) { ProxyStatus = HttpStatusCode.Unauthorized };

        var result = await _sut.VerifyAsync(ClusterOn(server), []);

        result.Collector.MetricsEndpointUnavailable.Should().BeTrue();
        result.Collector.CountConnectorEndpointUnavailable.Should().BeTrue();
        result.Collector.Issues.Should().HaveCount(2).And.OnlyContain(i =>
            i.Contains("rejected the kubeconfig credentials (HTTP 401)") && !i.Contains("not exposed"));
    }

    [Fact]
    public async Task VerifyAsync_WhenServiceProxyReturns403_ReportsMissingServicesProxyPermission()
    {
        using var server = new FakeKubernetesApiServer(Token) { ProxyStatus = HttpStatusCode.Forbidden };

        var result = await _sut.VerifyAsync(ClusterOn(server), []);

        result.Collector.Issues.Should().HaveCount(2).And.OnlyContain(i =>
            i.Contains("HTTP 403") && i.Contains("'services/proxy' in namespace 'otel-demo'"));
    }

    [Fact]
    public async Task VerifyAsync_WhenServiceProxyReturns503_KeepsCollectorConfigurationGuidance()
    {
        using var server = new FakeKubernetesApiServer(Token) { ProxyStatus = HttpStatusCode.ServiceUnavailable };

        var result = await _sut.VerifyAsync(ClusterOn(server), []);

        result.Collector.Issues.Should().Contain(i => i.StartsWith("Metrics endpoint unavailable on service 'otel-collector'"))
            .And.Contain(i => i.StartsWith("Count Connector metrics endpoint unavailable on port 8889"));
    }

    [Fact]
    public void ParseExportersFromYaml_WithValidConfig_ReturnsExporterNames()
    {
        var exporters = _sut.ParseExportersFromYaml("""
            exporters:
              otlp/jaeger: {}
              debug: {}
            """);

        exporters.Should().Equal("otlp/jaeger", "debug");
    }

    [Fact]
    public void ParseExportersFromYaml_WithInvalidYaml_ReturnsEmptyAndLogsWarning()
    {
        var exporters = _sut.ParseExportersFromYaml("exporters: [unclosed");

        exporters.Should().BeEmpty();
        _logger.Collector.GetSnapshot().Should().ContainSingle(r =>
            r.Level == LogLevel.Warning && r.Exception != null && r.Message.Contains("list its exporters"));
    }

    [Fact]
    public void CheckPrometheusBindAddress_WithInvalidYaml_AddsNoIssueAndLogsWarning()
    {
        var status = new CollectorStatus();

        _sut.CheckPrometheusBindAddress("service: [unclosed", status);

        status.Issues.Should().BeEmpty();
        _logger.Collector.GetSnapshot().Should().ContainSingle(r =>
            r.Level == LogLevel.Warning && r.Exception != null && r.Message.Contains("Prometheus bind address"));
    }
}
