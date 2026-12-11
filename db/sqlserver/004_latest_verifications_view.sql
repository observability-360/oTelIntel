-- Reporting view for third-party tools: the most recent run of each application/cluster pair,
-- with names and per-run service counts. Join dbo.VerificationServices on VerificationId for
-- the services of that run.
--
-- "Most recent" is the highest VerifiedAt, then the highest Id, the same rule the app uses, so
-- the view always shows the run the UI shows. Pairs that have never been verified are omitted.
--
-- Run after 003_verification_details.sql. Safe to re-run. Needs SQL Server 2016 SP1 or later.

CREATE OR ALTER VIEW dbo.LatestVerifications AS
SELECT r.Id AS VerificationId,
       r.ApplicationId, a.Name AS ApplicationName,
       r.ClusterId,     c.Name AS ClusterName,
       r.VerifiedAt, r.Success, r.ErrorMessage,
       r.CollectorReachable, r.CollectorReceivingTraces, r.CollectorReceivingMetrics, r.CollectorReceivingLogs,
       r.CollectorMetricsEndpointUnavailable, r.CollectorCountConnectorEndpointUnavailable,
       r.CollectorLogScan, r.CollectorLogScanNote,
       COALESCE(s.ServiceCount, 0)            AS ServiceCount,
       COALESCE(s.ServicesFoundInCluster, 0)  AS ServicesFoundInCluster,
       COALESCE(s.ServicesEmittingTraces, 0)  AS ServicesEmittingTraces,
       COALESCE(s.ServicesEmittingMetrics, 0) AS ServicesEmittingMetrics,
       COALESCE(s.ServicesEmittingLogs, 0)    AS ServicesEmittingLogs
FROM  (SELECT v.Id, v.ApplicationId, v.ClusterId, v.VerifiedAt, v.Success, v.ErrorMessage,
              v.CollectorReachable, v.CollectorReceivingTraces, v.CollectorReceivingMetrics, v.CollectorReceivingLogs,
              v.CollectorMetricsEndpointUnavailable, v.CollectorCountConnectorEndpointUnavailable,
              v.CollectorLogScan, v.CollectorLogScanNote,
              ROW_NUMBER() OVER (PARTITION BY v.ApplicationId, v.ClusterId
                                 ORDER BY v.VerifiedAt DESC, v.Id DESC) AS RunRank
       FROM   dbo.Verifications v) r
JOIN   dbo.Applications a ON a.Id = r.ApplicationId
JOIN   dbo.Clusters     c ON c.Id = r.ClusterId
-- Emitting is NULL when it could not be checked, which counts as not emitting.
LEFT JOIN (SELECT VerificationId,
                  COUNT(*)                                            AS ServiceCount,
                  SUM(CASE WHEN FoundInCluster  = 1 THEN 1 ELSE 0 END) AS ServicesFoundInCluster,
                  SUM(CASE WHEN EmittingTraces  = 1 THEN 1 ELSE 0 END) AS ServicesEmittingTraces,
                  SUM(CASE WHEN EmittingMetrics = 1 THEN 1 ELSE 0 END) AS ServicesEmittingMetrics,
                  SUM(CASE WHEN EmittingLogs    = 1 THEN 1 ELSE 0 END) AS ServicesEmittingLogs
           FROM   dbo.VerificationServices
           GROUP BY VerificationId) s ON s.VerificationId = r.Id
WHERE  r.RunRank = 1;
GO
