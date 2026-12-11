-- Reporting view for third-party tools: one row per service of each application/cluster pair's
-- most recent run, with the run's names and an IssueCount per service.
--
-- Built on dbo.LatestVerifications, so both views always agree on which run is latest.
-- VerificationServiceId joins to dbo.VerificationServiceIssues for the issue text. Runs with no
-- services have no rows here, but still appear in dbo.LatestVerifications.
--
-- Run after 004_latest_verifications_view.sql. Safe to re-run. Needs SQL Server 2016 SP1 or later.

CREATE OR ALTER VIEW dbo.LatestVerificationServices AS
SELECT lv.VerificationId, s.Id AS VerificationServiceId,
       lv.ApplicationId, lv.ApplicationName,
       lv.ClusterId,     lv.ClusterName,
       lv.VerifiedAt, lv.Success,
       s.Seq, s.ServiceName, s.OtelServiceName,
       s.HasTraces, s.HasMetrics, s.HasLogs,
       s.FoundInCluster, s.K8sServiceName, s.OtelEndpoint, s.K8sOtelServiceName, s.OtelEndpointConfigured,
       s.EmittingTraces, s.EmittingMetrics, s.EmittingLogs,
       s.TracesConfirmedAt, s.MetricsConfirmedAt, s.LogsConfirmedAt,
       -- A signal is OK when it is emitting, or when it is not expected and not emitting. NULL
       -- Emitting (Count Connector not checked) is not OK, because nothing was confirmed.
       CAST(CASE WHEN s.EmittingTraces  = 1 OR s.EmittingTraces  = s.HasTraces  THEN 1 ELSE 0 END AS bit) AS TracesOk,
       CAST(CASE WHEN s.EmittingMetrics = 1 OR s.EmittingMetrics = s.HasMetrics THEN 1 ELSE 0 END AS bit) AS MetricsOk,
       CAST(CASE WHEN s.EmittingLogs    = 1 OR s.EmittingLogs    = s.HasLogs    THEN 1 ELSE 0 END AS bit) AS LogsOk,
       -- Column aliases can't be referenced in the same SELECT, so AllOk repeats the three rules.
       CAST(CASE WHEN (s.EmittingTraces  = 1 OR s.EmittingTraces  = s.HasTraces)
                  AND (s.EmittingMetrics = 1 OR s.EmittingMetrics = s.HasMetrics)
                  AND (s.EmittingLogs    = 1 OR s.EmittingLogs    = s.HasLogs)    THEN 1 ELSE 0 END AS bit) AS AllOk,
       COALESCE(i.IssueCount, 0) AS IssueCount
FROM   dbo.LatestVerifications lv
JOIN   dbo.VerificationServices s ON s.VerificationId = lv.VerificationId
LEFT JOIN (SELECT VerificationServiceId, COUNT(*) AS IssueCount
           FROM   dbo.VerificationServiceIssues
           GROUP BY VerificationServiceId) i ON i.VerificationServiceId = s.Id;
GO
