# oTelIntel

oTelIntel checks whether the services in your source code are actually sending OpenTelemetry data from where they run in Kubernetes, all the way to your OpenTelemetry Collector.

**Contents**

- [What oTelIntel does](#what-otelintel-does)
- [How it works](#how-it-works)
- [Prerequisites](#prerequisites)
- [OpenTelemetry Collector configuration](#opentelemetry-collector-configuration)
- [Verification process in detail](#verification-process-in-detail)
- [Elixir analysis logic](#elixir-analysis-logic)
- [Data storage](#data-storage)
- [Running the tests](#running-the-tests)

---

## What oTelIntel does

Instrumenting a service with OpenTelemetry in code is only half the job. The service also has to be deployed with the right configuration, and the collector has to receive its traces, metrics and logs. oTelIntel checks each step and shows where the chain is broken.

- **In source code**, it scans your repositories for services and inspects each one for OpenTelemetry instrumentation of **traces**, **metrics** and **logs**. Supported languages and runtimes:
  - .NET (C#)
  - Java
  - Go
  - JavaScript and TypeScript
  - Python
  - Ruby
  - Elixir (see [Elixir analysis logic](#elixir-analysis-logic))
- **In the cluster**, for each service it finds in your source code, it looks for the matching Kubernetes Service or pod. It then checks that the pod is configured to send telemetry to an OpenTelemetry Collector.
- **At the collector**, it checks that the collector is running and receiving traces, metrics and logs. It also checks which of your services are actually emitting each signal.

---

## How it works

1. **Register your systems.** You add Git repositories, Kubernetes clusters and **Applications**. An application groups the repositories that make up a system and the clusters it runs in.
2. **Analyse the code.** oTelIntel clones (or pulls) each repository, finds the services in it, and records which signals each service is instrumented for and its `OTEL_SERVICE_NAME` where set.
3. **Verify against a cluster.** A verification run checks one application's services against one cluster. It does the following:
   - matches each service to a Kubernetes Service or pod
   - inspects the pod's `OTEL_*` environment variables
   - reads the collector's own counters to confirm it is receiving data
   - reads the Count Connector counters to see which services are emitting each signal
4. **Review the results.** Each run is stored. The **Telemetry Flow** screen shows the latest run for an application and cluster, with per-service *Emitting* indicators for traces, metrics and logs (T / M / L).

The [Verification process in detail](#verification-process-in-detail) section describes every step of a run.

---

## Prerequisites

- **.NET 10 SDK** to build and run oTelIntel.
- **Access to a Kubernetes cluster.** Use the kubeconfig content saved against the cluster, or the in-cluster service account when oTelIntel runs inside the cluster.
- **Git repositories reachable over HTTPS.** Only `https` repository URLs are accepted.
- **An OpenTelemetry Collector with the Count Connector exposed through a Prometheus exporter on port 8889.** See [OpenTelemetry Collector configuration](#opentelemetry-collector-configuration).
- **Optional login.** By default oTelIntel has no login, and anyone who can reach it can use the kubeconfigs it stores. Before exposing it on a shared network or in a cluster, set both `Auth:Username` and `Auth:PasswordHash` to require a single admin login. Generate the hash from the `oTelIntel` project folder with `dotnet run -- hash-password`, which prompts for the password and prints the hash; it does not save it. Setting only one of the two stops the app at startup. Supply them as environment variables (`Auth__Username`, `Auth__PasswordHash`) or Kubernetes Secrets, never in committed files.
- **Outside Development, this setting is required.** Supply it as an environment variable or Kubernetes Secret, never in a committed file:
  - `Secrets:MasterKey`: protects the encryption keys for stored kubeconfigs and connection strings. Back it up: if it is lost, the encrypted kubeconfigs cannot be recovered.
- **Docker** (optional), only to run the SQL Server and PostgreSQL tests. See [Running the tests](#running-the-tests).

---

## OpenTelemetry Collector configuration

oTelIntel requires specific configuration in your OpenTelemetry Collector to enable full per-service signal verification. The sections below describe each required feature and how to apply configuration changes to an existing collector. All three features are needed.

> **Shortcut:** when a verification raises either collector endpoint warning, the Clusters Edit screen shows a **Get YAML** button with the snippets below, filled in with that cluster's collector name and ports.

### Expose port 8889 on the collector Service

oTelIntel scrapes port 8889 through the Kubernetes API server's service proxy (`/api/v1/namespaces/<ns>/services/<collector>:8889/proxy/metrics`). If the collector **Service** does not expose 8889, every scrape fails with `503 (Service Unavailable)` and both collector endpoint warnings appear, however the collector itself is configured. Check with:

```bash
kubectl get svc otel-collector -n <namespace> -o jsonpath='{.spec.ports[*].port}'
```

If the collector is installed with the `opentelemetry-collector` Helm chart (under the `opentelemetry-collector:` key for the OpenTelemetry Demo chart), add to its values:

```yaml
ports:
  prom-otelintel:          # any lowercase name up to 15 characters
    enabled: true
    containerPort: 8889
    servicePort: 8889
    protocol: TCP
```

Otherwise patch the Service (`kubectl patch svc otel-collector -n <namespace> --patch-file expose-8889.yaml`). A later `helm upgrade` overwrites a direct patch.

```yaml
spec:
  ports:
    - name: prom-otelintel
      port: 8889
      targetPort: 8889
      protocol: TCP
```

### Collector internal telemetry (port 8889)

The Receiving Traces / Metrics / Logs indicators come from the collector's own `otelcol_receiver_accepted_*` counters, read on **port 8889**. They only appear there because a `periodic` reader under `service.telemetry.metrics` pushes the collector's internal telemetry back into its own `otlp` receiver, and the metrics pipeline re-exports it through the `prometheus` exporter.

> **Without this, the Receiving indicators are unavailable and the verification shows "Metrics endpoint unavailable".**

```yaml
exporters:
  prometheus:
    endpoint: 0.0.0.0:8889
service:
  pipelines:
    metrics:
      receivers: [otlp, ...]
      exporters: [..., prometheus]
  telemetry:
    metrics:
      level: detailed
      readers:
        - periodic:                          # pushes internal telemetry into the otlp receiver
            exporter:
              otlp:
                endpoint: http://otel-collector:4318
                insecure: true
                protocol: http/protobuf
            interval: 10000
            timeout: 5000
```

> **Keep the `periodic` reader**; removing it silently disables these indicators.

> **Port 8888 and the `pull` reader are not used by oTelIntel.** From Collector v0.104+ the internal metrics endpoint on 8888 is only served when a `pull` reader is configured. Add one only if something else needs it, for example a `prometheus` receiver that scrapes `${env:MY_POD_IP}:8888`, which scrapes nothing without it.

### Count Connector (per-service emission)

Per-service Emitting T / M / L indicators come from the [Count Connector](https://github.com/open-telemetry/opentelemetry-collector-contrib/tree/main/connector/countconnector), exposed through a `prometheus` exporter on port 8889. The complete configuration, as Helm values for the OpenTelemetry Demo chart, is in `helm/otel-demo/values.aks-agent-dev.yaml`; the parts oTelIntel depends on are:

```yaml
connectors:
  count:
    spans:
      otelcol.service.spans:
        resource_attributes: [{ key: service.name }]
    datapoints:
      otelcol.service.datapoints:
        resource_attributes: [{ key: service.name }]
    logrecords:
      otelcol.service.logrecords:
        resource_attributes: [{ key: service.name }]

exporters:
  prometheus:
    endpoint: 0.0.0.0:8889

service:
  pipelines:
    traces:
      exporters: [..., count]          # counts spans
    logs:
      exporters: [..., count]          # counts log records
    metrics/otelintel-in:              # counts metric data points received over OTLP
      receivers: [otlp]
      exporters: [count]
    metrics:
      receivers: [..., count]          # counters flow into the main metrics pipeline...
      exporters: [..., prometheus]     # ...and out on port 8889
```

> **Why a separate `metrics/otelintel-in` pipeline?** `count` is already a *receiver* of the main `metrics` pipeline. Adding it as an *exporter* of that same pipeline creates a cycle, which the collector rejects at startup. The dedicated intake pipeline shares the `otlp` receiver (the collector fans the data out to both pipelines) and only counts data points that services send over OTLP. It does not count collector-generated metrics such as spanmetrics or hostmetrics.

**Without the `metrics/otelintel-in` pipeline, EmittingMetrics is shown as not determined** and a collector issue is raised. Traces and logs are unaffected.

Configure the **Count Connector Port** field on the cluster record to match the exporter port (default `8889`).

> **Known limitation — DaemonSet collectors:** oTelIntel scrapes through the collector *Service*, so each request is answered by one collector pod. With a DaemonSet, each pod only counts telemetry from pods on its own node, so a single scrape sees only part of a multi-node cluster. The repeated scrape attempts reduce, but do not remove, the chance of missing a service. Single-node clusters (e.g. Kind) are not affected.

### Applying configuration changes to an existing collector

The collector configuration is held in a Kubernetes ConfigMap. There are three ways to update it.

#### Option A — kubectl edit (interactive)

Edit the ConfigMap directly in your terminal. This opens the full YAML in your default editor (`$EDITOR`):

```bash
kubectl edit configmap otel-collector-agent -n <namespace>
```

Make your changes, save, and quit. Then restart the collector pods to pick up the new config:

```bash
# DaemonSet (typical for node-level agents)
kubectl rollout restart daemonset/otel-collector-agent -n <namespace>

# Deployment (typical for a standalone gateway collector)
kubectl rollout restart deployment/otel-collector -n <namespace>
```

Verify the rollout completed successfully:

```bash
kubectl rollout status daemonset/otel-collector-agent -n <namespace>
```

#### Option B — kubectl apply (file-based, recommended for version-controlled config)

Export the current ConfigMap, edit it locally, then re-apply:

```bash
# Export
kubectl get configmap otel-collector-agent -n <namespace> -o yaml > otel-collector-agent.yaml

# Edit otel-collector-agent.yaml in your editor, then apply
kubectl apply -f otel-collector-agent.yaml

# Restart pods
kubectl rollout restart daemonset/otel-collector-agent -n <namespace>
```

#### Option C — Helm upgrade (if the collector was installed via Helm)

If your collector was deployed with a Helm chart (e.g. `open-telemetry/opentelemetry-collector`), the config is typically managed through `values.yaml`. Update your values file and run:

```bash
helm upgrade otel-collector open-telemetry/opentelemetry-collector \
  --namespace <namespace> \
  --values values.yaml
```

The Helm upgrade automatically performs a rolling restart of the collector pods. To confirm which Helm release manages your collector:

```bash
helm list -n <namespace>
```

### Verifying the configuration is active

After restarting the collector, confirm the metrics endpoint is active and receiving data:

```bash
# Query the collector's metrics endpoint via the Kubernetes API server proxy
kubectl get --raw "/api/v1/namespaces/default/services/otel-collector:8889/proxy/metrics" \
  | grep -E "otelcol_receiver_accepted_(spans|metric_points|log_records)_total"
```

If the counters are non-zero, the collector is receiving telemetry from your services.

Confirm the Count Connector counters are present, one series per emitting service:

```bash
kubectl get --raw "/api/v1/namespaces/default/services/otel-collector:8889/proxy/metrics" \
  | grep -E "^otelcol_service_(spans|datapoints|logrecords)_total"
```

If `otelcol_service_datapoints_total` is missing while services are sending metrics, the `metrics/otelintel-in` pipeline is not configured (see [Count Connector](#count-connector-per-service-emission)).

---

## Verification process in detail

The complete end-to-end flow of a verification run.

### 1. Load kubeconfig

Uses the cluster's in-cluster configuration, or the kubeconfig content saved against the cluster (stored encrypted in local SQLite, see [Data storage](#data-storage)). Builds an `IKubernetes` client pointed at that cluster's API server. Fails immediately if the kubeconfig is missing or invalid.

### 2. List all K8s Services in the namespace

Makes a single `ListNamespacedService` call for the configured namespace. This list is reused throughout — the API is not called per-service. Fails immediately if the namespace is unreachable.

### 3. Verify each application service

This runs once for every service in the application that has **Include** set.

**a) Find a matching K8s Service.** Three strategies, in order:

- Exact match on `OTEL_SERVICE_NAME` (if set) against the K8s Service name
- Exact match on the source-code service name against the K8s Service name
- Contains match (either name contains the other)

**b) If no K8s Service is found, fall back to the pod name prefix.** Lists all pods in the namespace and finds the first whose name starts with the service name or `OTEL_SERVICE_NAME`. If found, it is used directly with a warning issue added. If nothing is found, the service is marked Not Found and verification stops for that service.

**c) Get a running pod.**

- If matched via K8s Service: lists pods using the Service's label selector, picks the first Running pod (or any pod if none are Running)
- If matched via pod prefix: uses the matched pod directly

**d) Inspect pod environment variables.** Reads every container's env list looking for:

- `OTEL_EXPORTER_OTLP_ENDPOINT` — checks it exists and is a valid absolute URI; handles runtime-injected values (`valueFrom`) and Kubernetes variable substitution (`$(VAR)`)
- `OTEL_SERVICE_NAME` — records the value as configured in the pod

Issues are added for a missing endpoint or an invalid endpoint URL.

### 4. Verify the OTel Collector

**a)** Find the collector K8s Service by exact name match against the cluster's configured `CollectorServiceName`.

**b)** List collector pods using the Service's label selector.

**c)** Mark as Reachable if at least one pod is in Running phase with a pod IP.

**d)** Scrape the collector's Prometheus exporter endpoint (best-effort) via the Kubernetes API server service proxy on port 8889. If successful, inspects the output for:

- `otelcol_receiver_accepted_spans_total` → ReceivingTraces
- `otelcol_receiver_accepted_metric_points_total` → ReceivingMetrics
- `otelcol_receiver_accepted_log_records_total` → ReceivingLogs

These are aggregate counts across all services. They are the collector's internal telemetry, which only appears on port 8889 because the `periodic` OTLP reader under `service.telemetry.metrics` pushes it back into the collector's own metrics pipeline (see [Collector internal telemetry](#collector-internal-telemetry-port-8889)).

If the scrape fails (e.g. port 8889 not exposed), a warning issue is added but the collector remains marked Reachable.

**e) Discover exporters from the ConfigMap.** Tries to read a ConfigMap named after the collector service (trying suffixes `-config` and `-collector` as well), parses the YAML, and extracts the top-level `exporters` keys (e.g. `otlp/jaeger`, `debug`, `opensearch`).

### 5. Determine per-service emission (Count Connector)

**a)** Scrapes the Count Connector counters on the configured `CountConnectorPort` (default 8889) via the service proxy, `CountConnectorScrapeAttempts` times with `CountConnectorScrapeDelaySeconds` between attempts, and combines the results as described in 5e.

**b)** Only the Count Connector counters are used — one per signal, labelled with the originating service:

| Signal | Counter (as configured in `values.aks-agent-dev.yaml`) | Also accepted (connector default name) | Sets |
|---|---|---|---|
| Traces | `otelcol_service_spans_total` | `trace_span_count_total` | EmittingTraces, TracesCount |
| Metrics | `otelcol_service_datapoints_total` | `metric_datapoint_count_total` | EmittingMetrics, MetricsCount |
| Logs | `otelcol_service_logrecords_total` | `log_record_count_total` | EmittingLogs, LogsCount |

Names without the `_total` suffix are also accepted. A service is matched when the service-name part of the counter's `job` label equals its code-analysis `OTEL_SERVICE_NAME`, the pod's `OTEL_SERVICE_NAME`, or its source-code name (case-insensitive).

**c)** Other samples on the same endpoint (application metrics, spanmetrics, hostmetrics, etc.) are deliberately ignored. Earlier versions treated any non-Count-Connector sample as evidence of metrics emission, which marked every trace-emitting service as emitting metrics because spanmetrics output carries the service's own name.

**d)** If a signal's counter is absent from every scrape, emission for that signal is left **not determined** (blank in the UI) rather than reported as "not emitting", and a collector issue explains why. Absence means either no service has sent that signal within the exporter's `metric_expiration` window (default 5 minutes), or the collector is not configured to count it.

**e) Counts.** Each service's count per signal is stored with the run (TracesCount, MetricsCount, LogsCount) and shown in the tooltip of the Emitting T / M / L badges. What the number means:

- **It is the size of a batch, not a total or a rate.** The connector emits delta counts, and the Prometheus exporter keeps the latest batch's value for each series. It replaces the value when the next batch arrives, rather than adding to it, and drops the series after `metric_expiration`. Scraping does not reset it. So a value of 200 means "the last batch the exporter held for this service contained 200 spans", not "200 spans since the last check".
- **Within one scrape**, a service's series (one per pod or instance, say) are summed.
- **Across scrapes**, the largest of those per-scrape totals is kept. They are deliberately **not** added together: the same batch stays visible to every scrape until a new one replaces it, so three scrapes of one 200-span batch would add up to 600. Equally, batches that arrive and are replaced between two scrapes are never seen. The largest value is the most a single scrape actually saw.
- **The service is emitting when its count is above 0.** This is the same rule as before, which the boolean Emitting columns still record.
- **NULL** means the counter family was absent from every scrape (not determined, as in 5d). **0** means the counter was present but showed nothing for this service.
- **Only the candidate name with the largest count is used.** When a service's counts appear under more than one of its candidate names (5b), the largest is taken.
- Comparing counts between runs says little about traffic. Metrics batches in particular tend to be a constant size. If real volume is ever needed, use a cumulative counter instead, for example the `deltatocumulative` processor or the difference between two readings of the collector's own `otelcol_receiver_accepted_*` counters.
- With a DaemonSet collector, each scrape may be answered by a different pod (see the known limitation under [Count Connector](#count-connector-per-service-emission)). The count is then the largest batch seen on any one node, not a cluster-wide figure.

### 6. Persist and display

A run checks one application's services against one cluster, so it is recorded against that (application, cluster) pair. The completed `ClusterVerificationResult` is stored as a new row in the Verifications table, with its services, issues and collector details in their own tables, in whichever store holds the application data (SQLite, SQL Server or PostgreSQL); the latest 20 runs per pair are kept. The controller redirects to the Edit page (PRG), which shows the pair's latest run.

The Telemetry Flow screen shows the latest run for one pair at a time: pick an application, then one of its linked clusters.

Confirmed emission is carried forward from earlier scans and never demoted. A carried-forward signal keeps the count from the scan that confirmed it, so each count matches its "last confirmed" time. Use **Reset & Verify** to clear it — including any EmittingMetrics results recorded by the earlier heuristic described in 5c.

---

## Elixir analysis logic

Elixir OTel instrumentation follows different conventions from other supported languages. The analysis uses the following signals.

### Service detection

An Elixir service is identified by the presence of a `mix.exs` file at the service root.

### Service name extraction

The service name is extracted from the first matching source in order:

1. `OTEL_SERVICE_NAME` environment variable (any config file or shell export)
2. Elixir resource config: `config :opentelemetry, :resource, service: [name: "..."]`

### Traces

`HasTraces = true` when any of the following are found in the service's source files:

| Signal | Where it appears |
|---|---|
| `opentelemetry_exporter` dependency | `mix.exs` — the OTLP exporter; the primary evidence that spans are being shipped |
| `opentelemetry_phoenix` dependency | `mix.exs` — auto-instruments Phoenix request spans |
| `opentelemetry_bandit` dependency | `mix.exs` — auto-instruments Bandit HTTP spans |
| `opentelemetry_ecto` dependency | `mix.exs` — auto-instruments Ecto (database) queries |
| `opentelemetry_plug` dependency | `mix.exs` — auto-instruments Plug pipeline spans |
| `opentelemetry_tesla` / `opentelemetry_req` | `mix.exs` — auto-instruments outbound HTTP clients |
| `OpentelemetryPhoenix.setup` / `OpentelemetryBandit.setup` / `OpentelemetryEcto.setup` | `lib/**/application.ex` — explicit activation of auto-instrumentation |
| `config :opentelemetry, :processors` | `config/*.exs` — configures the batch processor/exporter pipeline |
| `OpenTelemetry.Tracer.with_span` / `start_span` / `:otel_tracer.with_span` | Any `.ex` file — manual span creation |
| `OTEL_TRACES_EXPORTER` environment variable | Any config file |

### Metrics

`HasMetrics = true` only when one of the following is found:

| Signal | Notes |
|---|---|
| `opentelemetry_telemetry_metrics` dependency in `mix.exs` | The bridge package that routes Phoenix `Telemetry.Metrics` events into the OTel metrics SDK |
| `OTEL_METRICS_EXPORTER` environment variable | Explicit OTel metrics exporter configuration |

> **Important:** The presence of `Telemetry.Metrics` (`import Telemetry.Metrics` in `lib/**/telemetry.ex`) is **not** treated as evidence of OTel metrics. `Telemetry.Metrics` is Phoenix's internal measurement bus — measurements stay in-process unless an explicit OTel bridge package is also present. Similarly, `telemetry_metrics_prometheus` is excluded because it targets a Prometheus endpoint, not an OTel backend.

### Logs

`HasLogs = true` only when one of the following is found:

| Signal | Notes |
|---|---|
| `opentelemetry_logger_metadata` dependency in `mix.exs` | Injects trace and span IDs into Elixir Logger metadata so logs can be correlated with traces — the most common Elixir log/OTel pattern |
| `OTEL_LOGS_EXPORTER` environment variable | Explicit OTel log exporter configuration |

> **Note:** Full OTel log export (shipping log records to an OTel backend) is rare in the Elixir ecosystem as of mid-2025. Most Elixir services correlate logs with traces via metadata injection rather than exporting log records through the OTel SDK.

---

## Data storage

oTelIntel always has a local SQLite database. By default it holds everything. The application data can instead be stored in SQL Server or PostgreSQL, chosen on the **Settings** page.

| Data | Where it lives |
|---|---|
| Applications, repositories, services, cluster details, application links, verification runs | Local SQLite (default) **or** SQL Server **or** PostgreSQL |
| Kubeconfig content (encrypted) | Always local SQLite (`ClusterSecrets`) |
| Storage setting and the external database's connection string (encrypted) | Always local SQLite (`StorageConfig`) |
| Data Protection key ring | Always local SQLite (`DataProtectionKeys`) |

Data lives in one place only: there is no syncing between stores. Only one external database is used at a time, so one connection string is saved, together with which database it is for.

**Local SQLite file.** Set by `ConnectionStrings:DefaultConnection`; the default is `Data Source=otelIntel.01.db`. That path is relative to the directory the process starts in, so run the app and its commands from the `oTelIntel` project folder (Visual Studio does this). Started from anywhere else, it silently creates a new, empty database there.

**Because kubeconfigs and the key ring stay local, an external database still needs the SQLite file on a persistent volume, so the Helm chart remains single-replica whichever store holds the data.**

### Switching to SQL Server or PostgreSQL

The switch is one-way and takes effect on restart. The running app keeps the store it started with.

1. **Back up** the SQLite file.
2. **Create the schema.** oTelIntel never creates or alters an external database's schema itself; a DBA runs the scripts, all safe to re-run.
   - **SQL Server:** [`db/sqlserver`](db/sqlserver) `002_app_schema.sql` and `003_verification_details.sql` (required), then the optional reporting views `004` and `005`. `002` renames a `dbo.Verifications` table left by the earlier verification-export proof of concept to `dbo.VerificationExports_PoC` rather than dropping it.
   - **PostgreSQL:** [`db/postgres`](db/postgres) `001_app_schema.sql` (required), then the optional reporting views `002` and `003`. Names are snake_case and unquoted (`application_clusters`, `verified_at`). The tables go in the first schema on the login's `search_path`, and the app must find them there, because its queries do not name a schema.
3. **Grant permissions.** The app login needs `SELECT, INSERT, UPDATE, DELETE` on the tables, and on PostgreSQL `USAGE` on their identity sequences. The one-off migration also needs `ALTER` on the tables on SQL Server (for `SET IDENTITY_INSERT`), or `UPDATE` on the sequences on PostgreSQL (to move them past the copied ids). Both can be revoked afterwards.
4. **Save and test the connection.** In **Settings**, choose **SQL Server** or **PostgreSQL**, save the connection string (stored encrypted, never displayed again) and click **Test connection**. It checks every table exists and is readable, and says whether the database is empty. Saving warns about settings that allow unencrypted or unverified connections: `Encrypt=False` or `TrustServerCertificate=True` on SQL Server, and any `SSL Mode` other than `VerifyCA` or `VerifyFull` on PostgreSQL (Npgsql's default, `Prefer`, can fall back to unencrypted).
5. **Copy the existing data.** Stop the app, then from the `oTelIntel` project folder run the command for the saved database:
   ```powershell
   dotnet run -- migrate-to-sqlserver
   dotnet run -- migrate-to-postgres
   ```
   It reads the connection string from the saved settings (never the command line), and refuses if that string is for the other database. It preserves all ids and copies every table in one transaction: all or nothing. It refuses if any target table already has rows, so it cannot create duplicates. Rows whose parent no longer exists are skipped and reported. Kubeconfigs are not copied.
6. **Switch.** Start the app, choose **Use SQL Server after restart** or **Use PostgreSQL after restart** in Settings, then restart. Until the restart, **Cancel switch** undoes it.

**Upgrading an existing external database.** When a newer version adds columns, re-run the required scripts (`003_verification_details.sql` on SQL Server, `001_app_schema.sql` on PostgreSQL). They only add what is missing. For example, the per-service Count columns (`TracesCount`, `MetricsCount`, `LogsCount`) are added this way, and older runs keep NULL in them. Until then, recording a verification run fails because the columns do not exist. Local SQLite upgrades itself at startup.

Settings refuses to switch while SQLite holds data but the external database is empty: run the migration first. A fresh installation can start directly on an empty database. Moving data between SQL Server and PostgreSQL, or back to SQLite, is not supported.

### If the external database becomes unavailable

Once switched, the app **refuses to start** if the database is unreachable or the schema is missing, rather than silently showing stale local data. It also refuses if the saved connection string is for a different database from the one selected. To go back to local SQLite:

```powershell
dotnet run -- storage use-sqlite
```

Then start the app normally. Anything written to the external database since the switch is not in SQLite.

### For developers

- Repository interfaces live in `oTelIntel/Data`, with implementations in `Data/Sqlite`, `Data/SqlServer` and `Data/Postgres`. `AddStorage` registers one set at startup.
- When a table changes, update `oTelIntel/Data/schema.sql` (SQLite, applied at startup), `db/sqlserver` and `db/postgres` (applied by a DBA), and the column lists in `Data/Migration/SqliteMigrationSource.cs`.
- Postgres queries alias every snake_case column to the PascalCase property (`verified_at AS VerifiedAt`); Dapper's global `MatchNamesWithUnderscores` is deliberately not used, because it would change mapping for every provider.
- All three implementations run the same contract tests (`oTelIntel.Tests/Data/Contracts`). Where the databases differ, the tests decide the behaviour: for example, names sort case-insensitively in all of them, and dates come back as UTC instants. PostgreSQL's `timestamptz` keeps microseconds, so the 7th digit of a .NET tick is lost there.

---

## Running the tests

```powershell
dotnet build oTelIntel.sln --nologo -clp:ErrorsOnly
dotnet test oTelIntel.sln --no-build --nologo
```

The SQL Server and PostgreSQL tests start throwaway databases in Docker with [Testcontainers](https://dotnet.testcontainers.org/) and apply the real `db/sqlserver` and `db/postgres` scripts. **When Docker is not running they are skipped**, and the suite still passes. With Docker a full run can take anywhere from about a minute to over ten minutes, most of it in the SQL Server tests. The first run also downloads the SQL Server image (about 1.5 GB) and `postgres:17.12-alpine` (about 300 MB).
