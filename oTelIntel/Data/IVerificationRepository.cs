using oTelIntel.Models;

namespace oTelIntel.Data;

/// <summary>Verification runs, keyed by (application, cluster).</summary>
public interface IVerificationRepository
{
    /// <summary>
    /// Records a run with all its details and prunes the pair's older runs beyond the retention
    /// limit. The run's time is <see cref="ClusterVerificationResult.ScanAt"/>.
    /// </summary>
    int Insert(int applicationId, int clusterId, ClusterVerificationResult result);

    Verification? GetLatest(int applicationId, int clusterId);
    int CountRuns(int applicationId, int clusterId);

    /// <summary>The latest run of each pair, most recent first.</summary>
    IReadOnlyList<VerificationSummary> GetRecentLatestPerPair(int limit);

    int CountVerifiedClusters();
}
