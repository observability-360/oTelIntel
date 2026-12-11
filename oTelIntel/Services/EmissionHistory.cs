using oTelIntel.Models;

namespace oTelIntel.Services;

/// <summary>
/// Makes confirmed emission sticky across verification runs of one application/cluster pair.
/// Moved out of ClustersController so the carry-forward rules can be unit-tested.
/// </summary>
public static class EmissionHistory
{
    /// <summary>
    /// Stamps confirmation timestamps for signals seen in the current scan, then carries forward
    /// any prior confirmations for signals not seen this time. Emission state is never demoted.
    /// A carried-forward signal keeps its prior count too, so each count describes the batch seen
    /// at its ConfirmedAt time rather than mixing runs.
    /// </summary>
    public static void Merge(ClusterVerificationResult current, ClusterVerificationResult? prior, DateTime now)
    {
        current.ScanAt = now;

        foreach (var svc in current.Services)
        {
            // Stamp signals confirmed in this scan
            if (svc.EmittingTraces == true)  svc.TracesConfirmedAt  = now;
            if (svc.EmittingMetrics == true) svc.MetricsConfirmedAt = now;
            if (svc.EmittingLogs == true)    svc.LogsConfirmedAt    = now;

            if (prior is null) continue;

            var priorSvc = prior.Services.FirstOrDefault(p => p.ServiceName == svc.ServiceName);
            if (priorSvc is null) continue;

            // Carry forward prior confirmations where this scan drew a blank
            if (svc.EmittingTraces != true && priorSvc.EmittingTraces == true)
            {
                svc.EmittingTraces    = true;
                svc.TracesConfirmedAt = priorSvc.TracesConfirmedAt;
                svc.TracesCount       = priorSvc.TracesCount;
            }
            if (svc.EmittingMetrics != true && priorSvc.EmittingMetrics == true)
            {
                svc.EmittingMetrics    = true;
                svc.MetricsConfirmedAt = priorSvc.MetricsConfirmedAt;
                svc.MetricsCount       = priorSvc.MetricsCount;
            }
            if (svc.EmittingLogs != true && priorSvc.EmittingLogs == true)
            {
                svc.EmittingLogs    = true;
                svc.LogsConfirmedAt = priorSvc.LogsConfirmedAt;
                svc.LogsCount       = priorSvc.LogsCount;
            }
        }
    }
}
