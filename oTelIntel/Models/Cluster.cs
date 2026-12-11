namespace oTelIntel.Models;

public class Cluster
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool UseInClusterConfig { get; set; }
    public string? KubeConfigContent { get; set; }
    public string Namespace { get; set; } = "default";
    public string CollectorServiceName { get; set; } = "opentelemetry-collector";
    public int CountConnectorPort { get; set; } = 8889;
    public int CountConnectorScrapeAttempts { get; set; } = 3;
    public int CountConnectorScrapeDelaySeconds { get; set; } = 5;
    /// <summary>Read-only, derived from Verifications: latest run against this cluster for any application.</summary>
    public DateTime? LastVerifiedAt { get; set; }
}
