using oTelIntel.Models;

namespace oTelIntel.ViewModels;

public class DashboardViewModel
{
    public int TotalApplications  { get; init; }
    public int ActiveApplications { get; init; }
    public int TotalRepos         { get; init; }
    public int AnalysedRepos      { get; init; }
    public int TotalClusters      { get; init; }
    public int VerifiedClusters   { get; init; }

    public IReadOnlyList<Repo>                RecentAnalyses      { get; init; } = [];
    public IReadOnlyList<VerificationSummary> RecentVerifications { get; init; } = [];
}
