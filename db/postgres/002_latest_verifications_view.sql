-- Reporting view for third-party tools: the most recent run of each application/cluster pair,
-- with names and per-run service counts. Join verification_services on verification_id for the
-- services of that run.
--
-- "Most recent" is the highest verified_at, then the highest id, the same rule the app uses, so
-- the view always shows the run the UI shows. Pairs that have never been verified are omitted.
--
-- Run after 001_app_schema.sql. Safe to re-run.

CREATE OR REPLACE VIEW latest_verifications AS
SELECT r.id AS verification_id,
       r.application_id, a.name AS application_name,
       r.cluster_id,     c.name AS cluster_name,
       r.verified_at, r.success, r.error_message,
       r.collector_reachable, r.collector_receiving_traces, r.collector_receiving_metrics, r.collector_receiving_logs,
       r.collector_metrics_endpoint_unavailable, r.collector_count_connector_endpoint_unavailable,
       r.collector_log_scan, r.collector_log_scan_note,
       COALESCE(s.service_count, 0)             AS service_count,
       COALESCE(s.services_found_in_cluster, 0) AS services_found_in_cluster,
       COALESCE(s.services_emitting_traces, 0)  AS services_emitting_traces,
       COALESCE(s.services_emitting_metrics, 0) AS services_emitting_metrics,
       COALESCE(s.services_emitting_logs, 0)    AS services_emitting_logs
FROM  (SELECT v.*,
              ROW_NUMBER() OVER (PARTITION BY v.application_id, v.cluster_id
                                 ORDER BY v.verified_at DESC, v.id DESC) AS run_rank
       FROM   verifications v) r
JOIN   applications a ON a.id = r.application_id
JOIN   clusters     c ON c.id = r.cluster_id
-- Emitting is NULL when it could not be checked, which counts as not emitting. Counts are integer
-- rather than COUNT's bigint, to match the SQL Server view.
LEFT JOIN (SELECT verification_id,
                  COUNT(*)::integer                                  AS service_count,
                  COUNT(*) FILTER (WHERE found_in_cluster)::integer  AS services_found_in_cluster,
                  COUNT(*) FILTER (WHERE emitting_traces)::integer   AS services_emitting_traces,
                  COUNT(*) FILTER (WHERE emitting_metrics)::integer  AS services_emitting_metrics,
                  COUNT(*) FILTER (WHERE emitting_logs)::integer     AS services_emitting_logs
           FROM   verification_services
           GROUP BY verification_id) s ON s.verification_id = r.id
WHERE  r.run_rank = 1;
