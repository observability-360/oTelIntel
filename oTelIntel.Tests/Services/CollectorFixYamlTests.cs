using FluentAssertions;
using oTelIntel.Models;
using oTelIntel.Services;
using YamlDotNet.RepresentationModel;

namespace oTelIntel.Tests.Services;

public class CollectorFixYamlTests
{
    private const int MetricsPort = ClusterVerificationService.CollectorMetricsPort;

    private static CollectorStatus Status(bool metrics = false, bool count = false) =>
        new() { MetricsEndpointUnavailable = metrics, CountConnectorEndpointUnavailable = count };

    private static IReadOnlyList<YamlSnippet> For(CollectorStatus status, int countPort = MetricsPort) =>
        CollectorFixYaml.For(status, "otel-collector", countPort);

    private static YamlMappingNode Parse(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return (YamlMappingNode)stream.Documents.Single().RootNode;
    }

    private static YamlNode At(YamlNode node, params string[] path) =>
        path.Aggregate(node, (current, key) => ((YamlMappingNode)current).Children[new YamlScalarNode(key)]);

    [Fact]
    public void For_WithNoEndpointWarnings_ReturnsNothing()
    {
        For(Status()).Should().BeEmpty();
    }

    [Fact]
    public void For_MetricsWarningOnly_ExposesPortAndAddsInternalTelemetryOnly()
    {
        var titles = For(Status(metrics: true)).Select(s => s.Title).ToList();

        titles.Should().Contain(t => t.StartsWith("Expose the port"));
        titles.Should().Contain(t => t.StartsWith("Collector internal telemetry"));
        titles.Should().NotContain(t => t.StartsWith("Count Connector"));
    }

    [Fact]
    public void For_CountWarningOnly_ExposesPortAndAddsCountConnectorOnly()
    {
        var titles = For(Status(count: true)).Select(s => s.Title).ToList();

        titles.Should().Contain(t => t.StartsWith("Count Connector"));
        titles.Should().NotContain(t => t.StartsWith("Collector internal telemetry"));
    }

    [Fact]
    public void For_BothWarnings_ExposesTheSharedPortOnce()
    {
        var snippets = For(Status(metrics: true, count: true));

        snippets.Should().HaveCount(4);
        var helmPorts = (YamlMappingNode)At(Parse(snippets[0].Yaml), "ports");
        helmPorts.Children.Should().ContainSingle();
    }

    [Fact]
    public void For_EverySnippet_IsValidYaml()
    {
        foreach (var snippet in For(Status(metrics: true, count: true), countPort: 9999))
        {
            var act = () => Parse(snippet.Yaml);
            act.Should().NotThrow(snippet.Title);
        }
    }

    [Fact]
    public void For_HelmPorts_MatchTheChartsPortShape()
    {
        var port = (YamlMappingNode)At(Parse(For(Status(metrics: true))[0].Yaml), "ports", "prom-otelintel");

        port.Children.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value.ToString())
            .Should().Equal(new Dictionary<string, string>
            {
                ["enabled"] = "true", ["containerPort"] = "8889", ["servicePort"] = "8889", ["protocol"] = "TCP"
            });
    }

    [Fact]
    public void For_ServicePatch_TargetsTheScrapedPort()
    {
        var ports = (YamlSequenceNode)At(Parse(For(Status(metrics: true))[1].Yaml), "spec", "ports");
        var port = (YamlMappingNode)ports.Children.Single();

        port.Children[new YamlScalarNode("port")].ToString().Should().Be("8889");
        port.Children[new YamlScalarNode("targetPort")].ToString().Should().Be("8889");
    }

    [Fact]
    public void For_InternalTelemetry_PushesToTheCollectorsOwnService()
    {
        var yaml = Parse(For(Status(metrics: true)).Single(s => s.Title.StartsWith("Collector internal")).Yaml);

        At(yaml, "exporters", "prometheus", "endpoint").ToString().Should().Be("0.0.0.0:8889");
        var reader = ((YamlSequenceNode)At(yaml, "service", "telemetry", "metrics", "readers")).Children.Single();
        At(reader, "periodic", "exporter", "otlp", "endpoint").ToString().Should().Be("http://otel-collector:4318");
    }

    [Fact]
    public void For_CountConnectorOnDifferentPort_ExposesBothPortsAndUsesASecondExporter()
    {
        var snippets = For(Status(metrics: true, count: true), countPort: 9999);

        ((YamlMappingNode)At(Parse(snippets[0].Yaml), "ports")).Children.Keys.Select(k => k.ToString())
            .Should().Equal("prom-otelintel", "prom-9999");
        var count = Parse(snippets.Single(s => s.Title.StartsWith("Count Connector")).Yaml);
        At(count, "exporters", "prometheus/count", "endpoint").ToString().Should().Be("0.0.0.0:9999");
    }

    [Fact]
    public void CheckCommand_UsesNamespaceServiceAndPort()
    {
        CollectorFixYaml.CheckCommand("otel-demo", "otel-collector", 8889)
            .Should().Be("""kubectl get --raw "/api/v1/namespaces/otel-demo/services/otel-collector:8889/proxy/metrics" """.TrimEnd());
    }
}
