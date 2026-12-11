-- Reporting view for third-party tools: one row per service of each application/cluster pair's
-- most recent run, with the run's names and an issue_count per service.
--
-- Built on latest_verifications, so both views always agree on which run is latest.
-- verification_service_id joins to verification_service_issues for the issue text. Runs with no
-- services have no rows here, but still appear in latest_verifications.
--
-- Run after 002_latest_verifications_view.sql. Safe to re-run.

CREATE OR REPLACE VIEW latest_verification_services AS
SELECT lv.verification_id, s.id AS verification_service_id,
       lv.application_id, lv.application_name,
       lv.cluster_id,     lv.cluster_name,
       lv.verified_at, lv.success,
       s.seq, s.service_name, s.otel_service_name,
       s.has_traces, s.has_metrics, s.has_logs,
       s.found_in_cluster, s.k8s_service_name, s.otel_endpoint, s.k8s_otel_service_name, s.otel_endpoint_configured,
       s.emitting_traces, s.emitting_metrics, s.emitting_logs,
       s.traces_confirmed_at, s.metrics_confirmed_at, s.logs_confirmed_at,
       ok.traces_ok, ok.metrics_ok, ok.logs_ok,
       ok.traces_ok AND ok.metrics_ok AND ok.logs_ok AS all_ok,
       COALESCE(i.issue_count, 0) AS issue_count
FROM   latest_verifications lv
JOIN   verification_services s ON s.verification_id = lv.verification_id
-- A signal is OK when it is emitting, or when it is not expected and not emitting. NULL emitting
-- (Count Connector not checked) is not OK, because nothing was confirmed.
CROSS JOIN LATERAL (
    SELECT COALESCE(s.emitting_traces  OR s.emitting_traces  = s.has_traces,  false) AS traces_ok,
           COALESCE(s.emitting_metrics OR s.emitting_metrics = s.has_metrics, false) AS metrics_ok,
           COALESCE(s.emitting_logs    OR s.emitting_logs    = s.has_logs,    false) AS logs_ok
) ok
LEFT JOIN (SELECT verification_service_id, COUNT(*)::integer AS issue_count
           FROM   verification_service_issues
           GROUP BY verification_service_id) i ON i.verification_service_id = s.id;
