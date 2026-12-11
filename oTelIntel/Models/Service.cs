namespace oTelIntel.Models;

public class Service
{
    public int Id { get; set; }
    public int RepoId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;
    public string? OtelServiceName { get; set; }
    public bool HasTraces { get; set; }
    public bool HasMetrics { get; set; }
    public bool HasLogs { get; set; }
    public bool Include { get; set; } = true;
}
