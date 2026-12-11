using oTelIntel.Models;

namespace oTelIntel.Services;

/// <param name="Title">Short heading for the snippet.</param>
/// <param name="Explanation">Where the snippet goes and why.</param>
/// <param name="Yaml">The snippet itself.</param>
public record YamlSnippet(string Title, string Explanation, string Yaml);

/// <summary>
/// YAML that fixes the collector endpoint warnings raised by a verification run, filled in with the
/// cluster's own settings. Matches helm/otel-demo/values.aks-agent-dev.yaml, the tested config.
/// </summary>
public static class CollectorFixYaml
{
    public static IReadOnlyList<YamlSnippet> For(
        CollectorStatus collector, string collectorServiceName, int countConnectorPort)
    {
        var metricsPort = ClusterVerificationService.CollectorMetricsPort;
        if (!collector.MetricsEndpointUnavailable && !collector.CountConnectorEndpointUnavailable)
            return [];

        // Both warnings come from scraping these ports through the Service, so exposing them comes first.
        var ports = new List<int>();
        if (collector.MetricsEndpointUnavailable) ports.Add(metricsPort);
        if (collector.CountConnectorEndpointUnavailable && !ports.Contains(countConnectorPort)) ports.Add(countConnectorPort);

        var snippets = new List<YamlSnippet>
        {
            new("Expose the port on the collector Service (Helm values)",
                "If the collector is installed with the opentelemetry-collector Helm chart, add this to its values " +
                "(under the opentelemetry-collector: key for the OpenTelemetry Demo chart), then run helm upgrade.",
                HelmPorts(ports)),
            new("Or patch the Service directly",
                $"kubectl patch svc {collectorServiceName} -n <namespace> --patch-file <this file>. " +
                "A later helm upgrade overwrites this, so prefer the Helm values when Helm manages the collector.",
                ServicePorts(ports))
        };

        if (collector.MetricsEndpointUnavailable)
            snippets.Add(new("Collector internal telemetry on port " + metricsPort,
                "Add to the collector config, keeping your existing receivers and exporters where '...' is shown. " +
                "The periodic reader pushes the collector's own metrics into its otlp receiver, and the metrics " +
                "pipeline re-exports them through the prometheus exporter.",
                InternalTelemetry(collectorServiceName, metricsPort)));

        if (collector.CountConnectorEndpointUnavailable)
            snippets.Add(new("Count Connector on port " + countConnectorPort,
                "Add to the collector config, keeping your existing receivers and exporters where '...' is shown. " +
                "metrics/otelintel-in is a separate pipeline because count is already a receiver of 'metrics'.",
                CountConnector(countConnectorPort, ExporterName(countConnectorPort, metricsPort))));

        return snippets;
    }

    /// <summary>A second prometheus exporter is needed only when the two ports differ.</summary>
    private static string ExporterName(int port, int metricsPort) => port == metricsPort ? "prometheus" : "prometheus/count";

    private static string PortName(int port) => port == ClusterVerificationService.CollectorMetricsPort ? "prom-otelintel" : $"prom-{port}";

    private static string HelmPorts(IEnumerable<int> ports) =>
        "ports:\n" + string.Concat(ports.Select(p =>
            $"""
              {PortName(p)}:
                enabled: true
                containerPort: {p}
                servicePort: {p}
                protocol: TCP

            """));

    private static string ServicePorts(IEnumerable<int> ports) =>
        "spec:\n  ports:\n" + string.Concat(ports.Select(p =>
            $"""
                - name: {PortName(p)}
                  port: {p}
                  targetPort: {p}
                  protocol: TCP

            """));

    private static string InternalTelemetry(string collectorServiceName, int port) =>
        $"""
        exporters:
          prometheus:
            endpoint: 0.0.0.0:{port}
        service:
          pipelines:
            metrics:
              receivers: [otlp, ...]
              exporters: [..., prometheus]
          telemetry:
            metrics:
              level: detailed
              readers:
                - periodic:
                    exporter:
                      otlp:
                        endpoint: http://{collectorServiceName}:4318
                        insecure: true
                        protocol: http/protobuf
                    interval: 10000
                    timeout: 5000
        """;

    private static string CountConnector(int port, string exporter) =>
        $"""
        connectors:
          count:
            spans:
              otelcol.service.spans:
                resource_attributes: [{"{ key: service.name }"}]
            datapoints:
              otelcol.service.datapoints:
                resource_attributes: [{"{ key: service.name }"}]
            logrecords:
              otelcol.service.logrecords:
                resource_attributes: [{"{ key: service.name }"}]
        exporters:
          {exporter}:
            endpoint: 0.0.0.0:{port}
        service:
          pipelines:
            traces:
              exporters: [..., count]
            logs:
              exporters: [..., count]
            metrics/otelintel-in:
              receivers: [otlp]
              exporters: [count]
            metrics:
              receivers: [..., count]
              exporters: [..., {exporter}]
        """;

    /// <summary>Shell command that shows whether the fix worked.</summary>
    public static string CheckCommand(string @namespace, string collectorServiceName, int port) =>
        $"kubectl get --raw \"/api/v1/namespaces/{@namespace}/services/{collectorServiceName}:{port}/proxy/metrics\"";
}
