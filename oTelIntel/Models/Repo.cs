namespace oTelIntel.Models;

public class Repo
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// The subdirectory analysis is limited to, relative to the repo root and normalised
    /// (e.g. "src"); null analyses the whole repository.
    /// </summary>
    public string? SourcePath { get; set; }

    public DateTime? LastAnalysedAt { get; set; }
}
