using oTelIntel.Models;
using oTelIntel.ViewModels;

namespace oTelIntel.Services;

/// <summary>
/// Turns one verification run into Flow board rows. Every row comes from the same run, so
/// "found in cluster" and emission are both specific to one application/cluster pair.
/// </summary>
public static class FlowBoardBuilder
{
    public static IReadOnlyList<FlowServiceRow> BuildRows(ClusterVerificationResult result) =>
        result.Services
            .Select(s => new FlowServiceRow(
                s.ServiceName,
                s.FoundInCluster,
                s.EmittingTraces,
                s.EmittingMetrics,
                s.EmittingLogs,
                StatusOf(s.EmittingTraces, s.EmittingMetrics, s.EmittingLogs)))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static FlowStatus StatusOf(bool? traces, bool? metrics, bool? logs)
    {
        if (traces == true || metrics == true || logs == true)
            return FlowStatus.Flowing;
        if (traces is null && metrics is null && logs is null)
            return FlowStatus.NotDetermined;
        return FlowStatus.NoSignal;
    }
}
