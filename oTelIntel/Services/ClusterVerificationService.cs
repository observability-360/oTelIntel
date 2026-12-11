using System.Diagnostics;
using System.Net;
using k8s;
using k8s.Models;
using oTelIntel.Models;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace oTelIntel.Services;

public class ClusterVerificationService(ILogger<ClusterVerificationService> logger)
{
    /// <summary>Port scraped for the collector's own otelcol_receiver_accepted_* counters.</summary>
    public const int CollectorMetricsPort = 8889;
    private readonly PrometheusTextParser      _prometheusParser  = new();
    private readonly CountConnectorAnnotator   _countAnnotator    = new();

    public async Task<ClusterVerificationResult> VerifyAsync(
        Cluster cluster,
        IReadOnlyList<Service> services,
        CancellationToken cancellationToken = default)
    {
        using var activity = Telemetry.Source.StartActivity("ClusterVerification.Verify");
        activity?.SetTag("cluster.id", cluster.Id);
        activity?.SetTag("k8s.namespace.name", cluster.Namespace);
        activity?.SetTag("verification.service_count", services.Count);

        logger.LogInformation("Verification started for cluster {ClusterId}, namespace {Namespace}, {ServiceCount} service(s)",
            cluster.Id, cluster.Namespace, services.Count);

        try
        {
            var result = await VerifyCoreAsync(cluster, services, cancellationToken);

            activity?.SetTag("verification.success", result.Success);
            if (result.Success)
            {
                activity?.SetTag("verification.services_found", result.Services.Count(s => s.FoundInCluster));
                activity?.SetTag("collector.reachable", result.Collector.Reachable);
                activity?.SetStatus(ActivityStatusCode.Ok);
                logger.LogInformation(
                    "Verification completed for cluster {ClusterId} — {FoundCount}/{ServiceCount} service(s) found, collector reachable: {CollectorReachable}, {IssueCount} collector issue(s)",
                    cluster.Id, result.Services.Count(s => s.FoundInCluster), result.Services.Count,
                    result.Collector.Reachable, result.Collector.Issues.Count);
            }
            else
            {
                // The cause was already logged, with its exception, where it was caught.
                activity?.SetStatus(ActivityStatusCode.Error, "Verification failed");
            }
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not handled here: the request pipeline logs it and shows the error page. Recorded on
            // the span so the trace shows where the run broke.
            activity.RecordFailure(ex);
            throw;
        }
    }

    /// <summary>
    /// Runs one Kubernetes API call in its own client span, so a trace names each call (the
    /// HttpClient span beneath it only shows the URL). Failures are recorded and re-thrown: the
    /// caller decides what a failed call means for the verification.
    /// </summary>
    private static async Task<T> K8sCallAsync<T>(string operation, string namespaceName, Func<Task<T>> call)
    {
        using var activity = Telemetry.Source.StartActivity($"K8s.{operation}", ActivityKind.Client);
        activity?.SetTag("k8s.namespace.name", namespaceName);
        try
        {
            return await call();
        }
        catch (Exception ex)
        {
            activity.RecordFailure(ex);
            throw;
        }
    }

    /// <summary>
    /// GETs a path through the API server's service proxy. The client applies token, exec-plugin and
    /// basic-auth credentials only inside its own typed calls — a request sent straight through its
    /// HttpClient carries just the client certificate, if any — so they are applied here. Without
    /// this, clusters that authenticate by token (typically AKS, EKS, GKE) answer 401.
    /// </summary>
    private static async Task<string> GetViaServiceProxyAsync(Kubernetes client, string proxyPath, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(client.BaseUri, proxyPath));
        if (client.Credentials is not null)
            await client.Credentials.ProcessHttpRequestAsync(request, cancellationToken);

        using var response = await client.HttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    /// <summary>
    /// Names an API server rejection of a service proxy call for what it is, or returns null for any
    /// other failure. Otherwise it would be reported as a collector that does not expose the port.
    /// </summary>
    private static string? DescribeProxyAccessFailure(Exception ex, string namespaceName, string serviceName, int port) =>
        (ex as HttpRequestException)?.StatusCode switch
        {
            HttpStatusCode.Unauthorized =>
                $"The API server rejected the kubeconfig credentials (HTTP 401) when proxying to service '{serviceName}' " +
                $"port {port}. The collector was not reached; check the credentials have not expired.",
            HttpStatusCode.Forbidden =>
                $"Access denied (HTTP 403) when proxying to service '{serviceName}' port {port}. The collector was not " +
                $"reached; the kubeconfig identity needs 'get' on 'services/proxy' in namespace '{namespaceName}'.",
            _ => null
        };

    private async Task<ClusterVerificationResult> VerifyCoreAsync(
        Cluster cluster,
        IReadOnlyList<Service> services,
        CancellationToken cancellationToken)
    {
        var result = new ClusterVerificationResult { Success = true };

        IKubernetes k8s;
        try
        {
            k8s = new Kubernetes(LoadKubernetesConfig(cluster));
        }
        catch (Exception ex)
        {
            var source = cluster.UseInClusterConfig ? "in-cluster service account" : "kubeconfig content";
            logger.LogError(ex, "Failed to load Kubernetes config for cluster {ClusterId} from {ConfigSource}", cluster.Id, source);
            Activity.Current.RecordFailure(ex, "Failed to load Kubernetes config");
            var detail = ex.InnerException is not null ? $" — {ex.InnerException.Message}" : string.Empty;
            return new ClusterVerificationResult
            {
                Success = false,
                ErrorMessage = $"Failed to load Kubernetes config ({source}): {ex.Message}{detail}"
            };
        }

        // Load all K8s services in the namespace once
        V1ServiceList k8sServiceList;
        try
        {
            k8sServiceList = await K8sCallAsync("ListNamespacedService", cluster.Namespace,
                () => k8s.CoreV1.ListNamespacedServiceAsync(cluster.Namespace, cancellationToken: cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Failed to list services in namespace {Namespace} of cluster {ClusterId}", cluster.Namespace, cluster.Id);
            Activity.Current.RecordFailure(ex, "Failed to connect to cluster");
            return new ClusterVerificationResult
            {
                Success = false,
                ErrorMessage = $"Failed to connect to cluster namespace '{cluster.Namespace}': {ex.Message}"
            };
        }

        var k8sServices = k8sServiceList.Items;

        // Verify each app service
        foreach (var svc in services)
        {
            var status = await VerifyServiceAsync(k8s, k8sServices, svc, cluster.Namespace, cancellationToken);
            result.Services.Add(status);
        }

        // Verify the OTel Collector
        (result.Collector, var collectorPodName) = await VerifyCollectorAsync(k8s, k8sServices, cluster.Namespace, cluster.CollectorServiceName, cancellationToken);

        // Annotate per-service trace and log emission from the Count Connector (port 8889)
        await AnnotateWithCountConnectorAsync(k8s, cluster, result.Services, result.Collector, cancellationToken);

        // Scan collector pod logs for errors and access issues
        await AnnotateWithCollectorLogsAsync(k8s, cluster, result.Collector, collectorPodName, cancellationToken);

        return result;
    }

    private KubernetesClientConfiguration LoadKubernetesConfig(Cluster cluster)
    {
        if (cluster.UseInClusterConfig)
            return KubernetesClientConfiguration.InClusterConfig();

        // BuildConfigFromConfigFile requires a path — write to a temp file and delete immediately.
        var tempPath = Path.Combine(Path.GetTempPath(), $"oti-kube-{Guid.NewGuid():N}");
        File.WriteAllText(tempPath, cluster.KubeConfigContent!);
        try
        {
            return KubernetesClientConfiguration.BuildConfigFromConfigFile(tempPath);
        }
        finally
        {
            try { File.Delete(tempPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A Warning, not Debug: the file holds cluster credentials and is now left on disk.
                logger.LogWarning(ex, "Could not delete temporary kubeconfig file {TempPath}; it contains cluster credentials and should be removed", tempPath);
            }
        }
    }

    private async Task<ServiceVerificationStatus> VerifyServiceAsync(
        IKubernetes k8s,
        IList<V1Service> k8sServices,
        Service service,
        string namespaceName,
        CancellationToken cancellationToken)
    {
        using var activity = Telemetry.Source.StartActivity("ClusterVerification.VerifyService");
        activity?.SetTag("app.service.name", service.Name);

        var status = new ServiceVerificationStatus
        {
            ServiceName = service.Name,
            OtelServiceName = service.OtelServiceName,
            HasTraces = service.HasTraces,
            HasMetrics = service.HasMetrics,
            HasLogs = service.HasLogs
        };

        // Try to find the matching K8s service:
        // 1. Exact/fuzzy match on K8s Service name or OTEL_SERVICE_NAME
        // 2. Fall back to pod name prefix match (for services with no K8s Service defined)
        var matchedK8sService = FindMatchingK8sService(k8sServices, service);

        V1Pod? runningPod;

        if (matchedK8sService is not null)
        {
            status.FoundInCluster = true;
            status.K8sServiceName = matchedK8sService.Metadata.Name;

            var selector = matchedK8sService.Spec?.Selector;
            if (selector is null || !selector.Any())
            {
                status.Issues.Add("Kubernetes service has no pod selector.");
                return status;
            }

            var labelSelector = string.Join(",", selector.Select(kvp => $"{kvp.Key}={kvp.Value}"));
            V1PodList pods;
            try
            {
                pods = await K8sCallAsync("ListNamespacedPod", namespaceName,
                    () => k8s.CoreV1.ListNamespacedPodAsync(namespaceName, labelSelector: labelSelector, cancellationToken: cancellationToken));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Failed to list pods for service {ServiceName} (selector {LabelSelector}) in namespace {Namespace}",
                    service.Name, labelSelector, namespaceName);
                activity.RecordFailure(ex, "Failed to list pods");
                status.Issues.Add($"Failed to list pods: {ex.Message}");
                return status;
            }

            runningPod = pods.Items.FirstOrDefault(p => p.Status?.Phase == "Running") ?? pods.Items.FirstOrDefault();
            if (runningPod is null)
            {
                status.Issues.Add("No pods found for this service.");
                return status;
            }
        }
        else
        {
            // No K8s Service — search for a pod whose name begins with the service name
            runningPod = await FindPodByNamePrefixAsync(k8s, namespaceName, service, cancellationToken);
            if (runningPod is null)
            {
                status.FoundInCluster = false;
                status.Issues.Add($"No Kubernetes service or pod found matching '{service.Name}'.");
                return status;
            }

            status.FoundInCluster = true;
            status.K8sServiceName = runningPod.Metadata.Name;
            status.Issues.Add("No Kubernetes Service defined — matched via pod name prefix.");
        }

        // Inspect pod environment variables
        InspectPodEnvVars(runningPod, status);

        activity?.SetTag("app.service.found_in_cluster", status.FoundInCluster);
        return status;
    }

    private static V1Service? FindMatchingK8sService(IList<V1Service> k8sServices, Service service)
    {
        var otelName = service.OtelServiceName?.ToLowerInvariant();
        var serviceName = service.Name.ToLowerInvariant();

        foreach (var k8sSvc in k8sServices)
        {
            var k8sName = k8sSvc.Metadata.Name.ToLowerInvariant();

            // Exact match on OTEL_SERVICE_NAME
            if (otelName is not null && k8sName == otelName)
                return k8sSvc;

            // Exact match on service name
            if (k8sName == serviceName)
                return k8sSvc;

            // Contains match
            if (k8sName.Contains(serviceName) || serviceName.Contains(k8sName))
                return k8sSvc;
        }

        return null;
    }

    private async Task<V1Pod?> FindPodByNamePrefixAsync(
        IKubernetes k8s,
        string namespaceName,
        Service service,
        CancellationToken cancellationToken)
    {
        V1PodList pods;
        try
        {
            pods = await K8sCallAsync("ListNamespacedPod", namespaceName,
                () => k8s.CoreV1.ListNamespacedPodAsync(namespaceName, cancellationToken: cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Reported to the user as "not found", which may be wrong: the lookup itself failed.
            logger.LogWarning(ex, "Failed to list pods in namespace {Namespace} while looking for service {ServiceName} by pod name prefix",
                namespaceName, service.Name);
            Activity.Current.RecordFailure(ex, "Failed to list pods");
            return null;
        }

        var serviceName = service.Name.ToLowerInvariant();
        var otelName = service.OtelServiceName?.ToLowerInvariant();

        return pods.Items.FirstOrDefault(p =>
        {
            var podName = p.Metadata.Name.ToLowerInvariant();
            return podName.StartsWith(serviceName) ||
                   (otelName is not null && podName.StartsWith(otelName));
        });
    }

    private static void InspectPodEnvVars(V1Pod pod, ServiceVerificationStatus status)
    {
        if (pod.Spec?.Containers is null) return;

        foreach (var container in pod.Spec.Containers)
        {
            if (container.Env is null) continue;

            foreach (var env in container.Env)
            {
                switch (env.Name)
                {
                    case "OTEL_EXPORTER_OTLP_ENDPOINT":
                        if (env.ValueFrom is not null)
                        {
                            // Value injected via ConfigMap/Secret/FieldRef — present but unreadable from spec
                            status.OtelEndpoint = "(injected at runtime)";
                            status.OtelEndpointConfigured = true;
                        }
                        else if (!string.IsNullOrWhiteSpace(env.Value) && env.Value.Contains("$("))
                        {
                            // Value uses Kubernetes env var substitution e.g. http://$(OTEL_COLLECTOR_NAME):4317
                            // — resolved at runtime by the kubelet
                            status.OtelEndpoint = env.Value;
                            status.OtelEndpointConfigured = true;
                        }
                        else
                        {
                            status.OtelEndpoint = env.Value;
                            status.OtelEndpointConfigured = !string.IsNullOrWhiteSpace(env.Value) &&
                                                            Uri.TryCreate(env.Value, UriKind.Absolute, out _);
                            if (!string.IsNullOrWhiteSpace(env.Value) && !status.OtelEndpointConfigured)
                                status.Issues.Add($"OTEL_EXPORTER_OTLP_ENDPOINT '{env.Value}' is not a valid URL.");
                        }
                        break;
                    case "OTEL_SERVICE_NAME":
                        status.K8sOtelServiceName = env.ValueFrom is not null ? "(injected at runtime)" : env.Value;
                        break;
                }
            }
        }

        if (!status.OtelEndpointConfigured)
            status.Issues.Add("OTEL_EXPORTER_OTLP_ENDPOINT is not configured on the pod.");
    }

    private async Task<(CollectorStatus Status, string? PodName)> VerifyCollectorAsync(
        IKubernetes k8s,
        IList<V1Service> k8sServices,
        string namespaceName,
        string collectorServiceName,
        CancellationToken cancellationToken)
    {
        using var activity = Telemetry.Source.StartActivity("ClusterVerification.VerifyCollector");
        activity?.SetTag("collector.service_name", collectorServiceName);

        var status = new CollectorStatus();

        // Find the collector service
        var collectorSvc = k8sServices.FirstOrDefault(s =>
            s.Metadata.Name.Equals(collectorServiceName, StringComparison.OrdinalIgnoreCase));

        if (collectorSvc is null)
        {
            status.Issues.Add($"OTel Collector service '{collectorServiceName}' not found in namespace '{namespaceName}'.");
            return (status, null);
        }

        // Get collector pods
        var selector = collectorSvc.Spec?.Selector;
        if (selector is null || !selector.Any())
        {
            status.Issues.Add("Collector service has no pod selector.");
            return (status, null);
        }

        var labelSelector = string.Join(",", selector.Select(kvp => $"{kvp.Key}={kvp.Value}"));
        V1PodList pods;
        try
        {
            pods = await K8sCallAsync("ListNamespacedPod", namespaceName,
                () => k8s.CoreV1.ListNamespacedPodAsync(namespaceName, labelSelector: labelSelector, cancellationToken: cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Failed to list collector pods for service {CollectorServiceName} (selector {LabelSelector}) in namespace {Namespace}",
                collectorServiceName, labelSelector, namespaceName);
            activity.RecordFailure(ex, "Failed to list collector pods");
            status.Issues.Add($"Failed to list collector pods: {ex.Message}");
            return (status, null);
        }

        var runningPods = pods.Items.Where(p => p.Status?.Phase == "Running" && !string.IsNullOrEmpty(p.Status?.PodIP)).ToList();
        if (!runningPods.Any())
        {
            status.Issues.Add("No running collector pods found.");
            return (status, null);
        }

        // Pods are running — the collector is reachable
        status.Reachable = true;
        var podName = runningPods.First().Metadata.Name;

        // Scrape Prometheus metrics via the K8s API server service proxy.
        // Using the service proxy (not pod proxy) avoids per-pod RBAC restrictions that exist on some
        // managed clusters (e.g. AKS) while also being more resilient — the API server load-balances
        // across healthy pods automatically.
        IReadOnlyList<PrometheusMetricSample>? samples = null;
        var metricsProxyPath = $"api/v1/namespaces/{namespaceName}/services/{collectorServiceName}:{CollectorMetricsPort}/proxy/metrics";
        logger.LogDebug("K8s proxy GET {ProxyPath}", metricsProxyPath);
        try
        {
            var raw = await K8sCallAsync("ProxyCollectorMetrics", namespaceName,
                () => GetViaServiceProxyAsync((Kubernetes)k8s, metricsProxyPath, cancellationToken));
            samples = _prometheusParser.Parse(raw);
            logger.LogInformation("Collector metrics scraped via {ProxyPath} — {SampleCount} samples parsed", metricsProxyPath, samples.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Collector metrics unavailable at {ProxyPath}", metricsProxyPath);
            activity.RecordFailure(ex, "Collector metrics unavailable");
            status.MetricsEndpointUnavailable = true;
            status.Issues.Add(DescribeProxyAccessFailure(ex, namespaceName, collectorServiceName, CollectorMetricsPort) ??
                $"Metrics endpoint unavailable on service '{collectorServiceName}' (port {CollectorMetricsPort}): {ex.Message} — " +
                $"The collector's internal telemetry metrics are not exposed on port {CollectorMetricsPort}. " +
                $"Check the Service exposes port {CollectorMetricsPort}, and that a periodic reader under " +
                $"service.telemetry.metrics feeds the metrics pipeline's prometheus exporter " +
                $"(see README § 'Collector internal telemetry').");
        }

        if (samples is null) return (status, podName);

        status.ReceivingTraces = _prometheusParser.Sum(samples, "otelcol_receiver_accepted_spans_total") > 0;
        status.ReceivingMetrics = _prometheusParser.Sum(samples, "otelcol_receiver_accepted_metric_points_total") > 0;
        status.ReceivingLogs = _prometheusParser.Sum(samples, "otelcol_receiver_accepted_log_records_total") > 0;

        // Parse pipeline config and check telemetry settings from ConfigMap
        var (exporters, configYaml) = await ReadCollectorConfigAsync(k8s, namespaceName, collectorServiceName, cancellationToken);
        status.Exporters = exporters;
        if (configYaml is not null)
            CheckPrometheusBindAddress(configYaml, status);

        return (status, podName);
    }

    private static readonly string[] ConfigMapDataKeys = ["config.yaml", "collector.yaml", "otelcol-config.yaml", "config", "relay"];

    private async Task<(List<string> Exporters, string? ConfigYaml)> ReadCollectorConfigAsync(
        IKubernetes k8s,
        string namespaceName,
        string collectorServiceName,
        CancellationToken cancellationToken)
    {
        var candidateNames = new[]
        {
            collectorServiceName,
            $"{collectorServiceName}-config",
            $"{collectorServiceName}-collector"
        };

        foreach (var name in candidateNames)
        {
            logger.LogDebug("K8s GET ConfigMap {Namespace}/{ConfigMapName}", namespaceName, name);
            V1ConfigMap? cm;
            try
            {
                cm = await K8sCallAsync("ReadNamespacedConfigMap", namespaceName,
                    () => k8s.CoreV1.ReadNamespacedConfigMapAsync(name, namespaceName, cancellationToken: cancellationToken));
                logger.LogDebug("ConfigMap {Namespace}/{ConfigMapName} found — keys: {Keys}", namespaceName, name, string.Join(", ", cm?.Data?.Keys ?? []));
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "ConfigMap {Namespace}/{ConfigMapName} not found", namespaceName, name);
                continue;
            }

            if (cm?.Data is null) continue;

            foreach (var key in ConfigMapDataKeys)
            {
                if (!cm.Data.TryGetValue(key, out var yaml) || string.IsNullOrWhiteSpace(yaml)) continue;

                logger.LogInformation("Collector config read from ConfigMap {Namespace}/{ConfigMapName} key '{Key}'", namespaceName, name, key);
                return (ParseExportersFromYaml(yaml), yaml);
            }
        }

        logger.LogWarning("No collector ConfigMap found in namespace {Namespace} for service {CollectorServiceName}", namespaceName, collectorServiceName);
        return (new List<string>(), null);
    }

    internal void CheckPrometheusBindAddress(string yaml, CollectorStatus status)
    {
        try
        {
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build();

            var root = deserializer.Deserialize<Dictionary<object, object>>(yaml);
            if (root is null) return;

            // Navigate: service → telemetry → metrics → readers
            if (!TryGetNestedDict(root, "service", out var service)) return;
            if (!TryGetNestedDict(service, "telemetry", out var telemetry)) return;
            if (!TryGetNestedDict(telemetry, "metrics", out var metrics)) return;
            if (!metrics.TryGetValue("readers", out var readersObj) || readersObj is not List<object> readers) return;

            foreach (var item in readers)
            {
                if (item is not Dictionary<object, object> reader) continue;
                if (!TryGetNestedDict(reader, "pull", out var pull)) continue;
                if (!TryGetNestedDict(pull, "exporter", out var exporter)) continue;
                if (!TryGetNestedDict(exporter, "prometheus", out var prometheus)) continue;

                var host = prometheus.TryGetValue("host", out var hostObj) ? hostObj?.ToString() : null;
                if (host is not null && host != "0.0.0.0")
                {
                    var port = prometheus.TryGetValue("port", out var portObj) ? portObj?.ToString() : CollectorMetricsPort.ToString();
                    status.Issues.Add(
                        $"Prometheus metrics endpoint is bound to '{host}' (port {port}) rather than 0.0.0.0 — " +
                        $"connections from localhost (e.g. kubectl port-forward) will be refused. " +
                        $"Change to host: 0.0.0.0 in service.telemetry.metrics.readers[pull].exporter.prometheus.");
                }
                return;
            }
        }
        catch (Exception ex)
        {
            // Best-effort: the check is skipped, the rest of the verification is unaffected.
            logger.LogWarning(ex, "Could not parse the collector config to check the Prometheus bind address; check skipped");
        }
    }

    private static bool TryGetNestedDict(Dictionary<object, object> source, string key, out Dictionary<object, object> value)
    {
        if (source.TryGetValue(key, out var obj) && obj is Dictionary<object, object> dict)
        {
            value = dict;
            return true;
        }
        value = null!;
        return false;
    }

    internal List<string> ParseExportersFromYaml(string yaml)
    {
        try
        {
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build();

            var root = deserializer.Deserialize<Dictionary<object, object>>(yaml);
            if (root is null || !root.TryGetValue("exporters", out var exportersObj))
                return new List<string>();

            if (exportersObj is not Dictionary<object, object> exportersDict)
                return new List<string>();

            return exportersDict.Keys
                .Select(k => k.ToString() ?? string.Empty)
                .Where(k => k.Length > 0)
                .ToList();
        }
        catch (Exception ex)
        {
            // The UI then shows no exporters, which on its own looks like a misconfigured collector.
            logger.LogWarning(ex, "Could not parse the collector config to list its exporters; none will be shown");
            return new List<string>();
        }
    }

    /// <summary>
    /// Scrapes the Count Connector Prometheus endpoint (port 8889) multiple times and uses the
    /// union of all results to determine which services are actively emitting traces and logs to
    /// the collector. Multiple attempts are needed because the connector only emits a metric for
    /// a service in the current collection window — a service with low traffic may be absent from
    /// any single scrape.
    /// </summary>
    private async Task AnnotateWithCountConnectorAsync(
        IKubernetes k8s,
        Cluster cluster,
        List<ServiceVerificationStatus> serviceStatuses,
        CollectorStatus collectorStatus,
        CancellationToken cancellationToken)
    {
        var proxyPath = $"api/v1/namespaces/{cluster.Namespace}/services/{cluster.CollectorServiceName}:{cluster.CountConnectorPort}/proxy/metrics";

        var allScrapes = new List<IReadOnlyList<PrometheusMetricSample>>();
        bool anySucceeded = false;
        Exception? lastFailure = null;

        for (int attempt = 1; attempt <= cluster.CountConnectorScrapeAttempts; attempt++)
        {
            if (attempt > 1)
            {
                logger.LogDebug("Count Connector scrape attempt {Attempt}/{Total} — waiting {Delay}s", attempt, cluster.CountConnectorScrapeAttempts, cluster.CountConnectorScrapeDelaySeconds);
                await Task.Delay(TimeSpan.FromSeconds(cluster.CountConnectorScrapeDelaySeconds), cancellationToken);
            }

            using var activity = Telemetry.Source.StartActivity("ClusterVerification.ScrapeCountConnector");
            activity?.SetTag("scrape.attempt", attempt);

            logger.LogDebug("Count Connector K8s proxy GET {ProxyPath} (attempt {Attempt}/{Total})", proxyPath, attempt, cluster.CountConnectorScrapeAttempts);
            try
            {
                var raw = await GetViaServiceProxyAsync((Kubernetes)k8s, proxyPath, cancellationToken);
                allScrapes.Add(_prometheusParser.Parse(raw));
                anySucceeded = true;
                logger.LogInformation("Count Connector metrics scraped (attempt {Attempt}/{Total}) via {ProxyPath}", attempt, cluster.CountConnectorScrapeAttempts, proxyPath);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Count Connector scrape failed (attempt {Attempt}/{Total}) at {ProxyPath}", attempt, cluster.CountConnectorScrapeAttempts, proxyPath);
                activity.RecordFailure(ex, "Count Connector scrape failed");
                lastFailure = ex;
            }
        }

        if (!anySucceeded)
        {
            collectorStatus.CountConnectorEndpointUnavailable = true;
            collectorStatus.Issues.Add(
                (lastFailure is null ? null : DescribeProxyAccessFailure(lastFailure, cluster.Namespace, cluster.CollectorServiceName, cluster.CountConnectorPort)) ??
                $"Count Connector metrics endpoint unavailable on port {cluster.CountConnectorPort} — " +
                $"per-service trace and log emission cannot be determined. " +
                $"Ensure the Count Connector is configured with a Prometheus exporter on port {cluster.CountConnectorPort} " +
                $"(see the Count Connector section of the README).");
            return;
        }

        var coverage = _countAnnotator.Annotate(allScrapes, serviceStatuses);

        foreach (var (signal, counted) in new[]
                 {
                     ("spans",              coverage.TracesCounted),
                     ("metric data points", coverage.MetricsCounted),
                     ("log records",        coverage.LogsCounted)
                 })
        {
            if (counted) continue;
            collectorStatus.Issues.Add(
                $"No Count Connector counter for {signal} found on port {cluster.CountConnectorPort} — " +
                $"per-service {signal} emission cannot be determined. Either no service has sent {signal} recently, " +
                $"or the collector is not counting them (see README § 'Count Connector').");
        }

        logger.LogInformation(
            "Count Connector annotation complete across {ScrapeCount} scrape(s) — counters present: traces={TracesCounted} metrics={MetricsCounted} logs={LogsCounted}",
            allScrapes.Count, coverage.TracesCounted, coverage.MetricsCounted, coverage.LogsCounted);
    }

    private const int LogScanTimeoutSeconds = 10;
    private const int LogErrorDisplayLimit  = 20;
    private const int LogLineDisplayLength  = 300;
    // Matches the Prometheus exporter's default metric_expiration (5 min), so the log scan
    // covers the same period the Count Connector results describe.
    private const int LogScanWindowSeconds  = 300;
    private const int LogScanTailLines      = 500;

    private async Task AnnotateWithCollectorLogsAsync(
        IKubernetes k8s,
        Cluster cluster,
        CollectorStatus collectorStatus,
        string? podName,
        CancellationToken cancellationToken)
    {
        if (podName is null)
            return;

        using var activity = Telemetry.Source.StartActivity("ClusterVerification.ScanCollectorLogs");
        activity?.SetTag("k8s.pod.name", podName);

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(LogScanTimeoutSeconds));
        using var linkedCts  = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        logger.LogDebug("Collector log scan — pod {PodName}, last {WindowSeconds}s, tail {TailLines} lines",
            podName, LogScanWindowSeconds, LogScanTailLines);

        try
        {
            using var logStream = await K8sCallAsync("ReadNamespacedPodLog", cluster.Namespace,
                () => k8s.CoreV1.ReadNamespacedPodLogAsync(
                    name:               podName,
                    namespaceParameter: cluster.Namespace,
                    sinceSeconds:       LogScanWindowSeconds,
                    tailLines:          LogScanTailLines,
                    cancellationToken:  linkedCts.Token));

            using var reader     = new StreamReader(logStream);
            var       logContent = await reader.ReadToEndAsync(linkedCts.Token);

            logger.LogInformation("Collector log scan complete — pod {PodName}, {Length} bytes", podName, logContent.Length);

            collectorStatus.LogScan = LogScanOutcome.Success;
            ParseCollectorLogs(logContent, collectorStatus);
        }
        catch (k8s.Autorest.HttpOperationException ex) when (
            ex.Response?.StatusCode == HttpStatusCode.Forbidden ||
            ex.Response?.StatusCode == HttpStatusCode.NotFound)
        {
            var isForbidden = ex.Response?.StatusCode == HttpStatusCode.Forbidden;
            var note = isForbidden
                ? $"Log scan access denied (HTTP 403) — the kubeconfig service account requires 'pods/log' access " +
                  $"in namespace '{cluster.Namespace}' to enable this check."
                : $"Log scan unavailable (HTTP 404) — pod '{podName}' may have been rescheduled since verification started.";

            collectorStatus.LogScan    = LogScanOutcome.AccessDenied;
            collectorStatus.LogScanNote = note;
            collectorStatus.Issues.Add(note);
            logger.LogWarning(ex, "Collector log scan failed for pod {PodName}: HTTP {StatusCode}",
                podName, ex.Response?.StatusCode);
            activity.RecordFailure(ex, isForbidden ? "Log access denied" : "Collector pod not found");
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            var note = $"Log scan timed out after {LogScanTimeoutSeconds} seconds.";
            collectorStatus.LogScan    = LogScanOutcome.Unavailable;
            collectorStatus.LogScanNote = note;
            logger.LogWarning("Collector log scan timed out for pod {PodName}", podName);
            activity?.SetStatus(ActivityStatusCode.Error, "Log scan timed out");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Collector log scan failed unexpectedly for pod {PodName}", podName);
            activity.RecordFailure(ex, "Log scan failed");
            collectorStatus.LogScan    = LogScanOutcome.Unavailable;
            collectorStatus.LogScanNote = "Log scan failed — see application logs for details.";
        }
    }

    private static void ParseCollectorLogs(string logContent, CollectorStatus status)
    {
        foreach (var line in logContent.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (status.LogErrors.Count >= LogErrorDisplayLimit)
                break;

            if (IsErrorOrWarnLine(line))
                status.LogErrors.Add(line.Length > LogLineDisplayLength
                    ? string.Concat(line.AsSpan(0, LogLineDisplayLength), "…")
                    : line);
        }
    }

    private static bool IsErrorOrWarnLine(string line)
    {
        // JSON log format: {"level":"error",...} or {"level":"warn",...}
        if (line.Contains("\"level\":\"error\"", StringComparison.Ordinal) ||
            line.Contains("\"level\":\"warn\"", StringComparison.Ordinal))
            return true;

        // Text log format (tab-delimited): "timestamp\tlevel\tcaller\tmessage"
        var firstTab = line.IndexOf('\t');
        if (firstTab < 0 || firstTab >= line.Length - 1)
            return false;

        var secondTab  = line.IndexOf('\t', firstTab + 1);
        var levelSpan  = secondTab >= 0
            ? line.AsSpan(firstTab + 1, secondTab - firstTab - 1)
            : line.AsSpan(firstTab + 1);

        return levelSpan.Equals("error", StringComparison.OrdinalIgnoreCase) ||
               levelSpan.Equals("warn",  StringComparison.OrdinalIgnoreCase) ||
               levelSpan.Equals("warning", StringComparison.OrdinalIgnoreCase);
    }
}
