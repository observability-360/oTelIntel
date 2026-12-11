using System.Text.RegularExpressions;

namespace oTelIntel.Services;

public static class OtelInspectorService
{
    private static readonly HashSet<string> InspectableLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "C#", "Java", "Go", "Ruby", "JavaScript", "Python", "TypeScript", "Elixir"
    };

    public record InspectionResult(
        string? OtelServiceName,
        bool HasTraces,
        bool HasMetrics,
        bool HasLogs);

    /// <summary>
    /// Reads the service's source files for OTel usage. Files that cannot be read are skipped,
    /// and the result may then miss signals they would have shown, so they are logged.
    /// </summary>
    public static async Task<InspectionResult> InspectAsync(string servicePath, string language, ILogger logger)
    {
        if (!InspectableLanguages.Contains(language) || !Directory.Exists(servicePath))
            return new InspectionResult(null, false, false, false);

        string? otelServiceName = null;
        bool hasTraces = false, hasMetrics = false, hasLogs = false;
        var unreadable = 0;

        var files = Directory.EnumerateFiles(servicePath, "*.*", SearchOption.AllDirectories)
            .Where(f => !IsIgnoredPath(f));

        foreach (var file in files)
        {
            string content;
            try { content = await File.ReadAllTextAsync(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unreadable++;
                logger.LogDebug(ex, "Skipped unreadable file {FilePath}", file);
                continue;
            }

            otelServiceName ??= ExtractServiceName(content);
            hasTraces  |= DetectTraces(content, language);
            hasMetrics |= DetectMetrics(content, language);
            hasLogs    |= DetectLogs(content, language);

            // Short-circuit if we have everything
            if (otelServiceName is not null && hasTraces && hasMetrics && hasLogs)
                break;
        }

        // One summary at Warning, the individual files at Debug, so a large unreadable tree does
        // not flood the log.
        if (unreadable > 0)
            logger.LogWarning("Skipped {UnreadableCount} unreadable file(s) while inspecting {ServicePath}; detected signals may be incomplete",
                unreadable, servicePath);

        return new InspectionResult(otelServiceName, hasTraces, hasMetrics, hasLogs);
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static bool IsIgnoredPath(string path) =>
        path.Contains(".git")         ||
        path.Contains("node_modules") ||
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
        path.Contains("/bin/") || path.Contains("/obj/");

    private static string? ExtractServiceName(string content)
    {
        // OTEL_SERVICE_NAME=name  /  OTEL_SERVICE_NAME: "name"  /  OTEL_SERVICE_NAME = 'name'
        var m = Regex.Match(content, @"OTEL_SERVICE_NAME\s*[=:""'\s]+([a-zA-Z0-9\-_.]+)");
        if (m.Success) return m.Groups[1].Value.Trim('"', '\'', ' ');

        // C# / Java:  .AddService("Name")
        m = Regex.Match(content, @"\.AddService\(\s*""([a-zA-Z0-9\-_.]+)""\s*\)");
        if (m.Success) return m.Groups[1].Value;

        // Java properties:  service.name=name
        m = Regex.Match(content, @"service\.name\s*=\s*([a-zA-Z0-9\-_.]+)");
        if (m.Success) return m.Groups[1].Value;

        // Ruby:  service_name: "name"
        m = Regex.Match(content, @"service_name:\s*[""']([a-zA-Z0-9\-_.]+)[""']");
        if (m.Success) return m.Groups[1].Value;

        // Elixir:  config :opentelemetry, :resource, service: [name: "my-service"]
        //      or  config :opentelemetry, resource: [service: [name: "my-service"]]
        m = Regex.Match(content, @"service:\s*\[name:\s*[""']([a-zA-Z0-9\-_.]+)[""']");
        if (m.Success) return m.Groups[1].Value;

        return null;
    }

    private static bool DetectTraces(string content, string language) => language switch
    {
        "C#" => ContainsAny(content,
            "AddTracing", "WithTracing",
            "OTEL_TRACES_EXPORTER", "AddOtlpExporter"),

        "Go" => ContainsAny(content,
            "go.opentelemetry.io/otel/trace", "sdktrace",
            "OTEL_TRACES_EXPORTER"),

        "JavaScript" or "TypeScript" => ContainsAny(content,
            "@opentelemetry/sdk-trace", "exporter-trace-otlp",
            "trace.getTracer", "OTEL_TRACES_EXPORTER"),

        "Python" => ContainsAny(content,
            "TracerProvider", "trace.get_tracer",
            "opentelemetry.trace", "OTEL_TRACES_EXPORTER"),

        "Java" => ContainsAny(content,
            "SdkTracerProvider", "getTracer",
            "opentelemetry-exporter", "OTEL_TRACES_EXPORTER"),

        "Ruby" => ContainsAny(content,
            "OpenTelemetry::Trace", "tracer_provider",
            "OTEL_TRACES_EXPORTER"),

        // Elixir OTel traces:
        //   Primary signal — mix.exs deps: opentelemetry_exporter ships spans; the *_phoenix/*_bandit/*_ecto
        //   packages are auto-instrumentation wrappers that only make sense alongside it.
        //   Secondary signals — explicit setup calls in application.ex, exporter config stanza in
        //   config/runtime.exs, and manual span creation via the Tracer API.
        "Elixir" => ContainsAny(content,
            "opentelemetry_exporter",          // OTLP exporter dep in mix.exs
            "opentelemetry_phoenix",           // Phoenix auto-instrumentation
            "opentelemetry_bandit",            // Bandit HTTP auto-instrumentation
            "opentelemetry_ecto",              // Ecto (DB) auto-instrumentation
            "opentelemetry_plug",              // Plug pipeline auto-instrumentation
            "opentelemetry_tesla",             // Tesla HTTP client auto-instrumentation
            "opentelemetry_req",               // Req HTTP client auto-instrumentation
            "OpentelemetryPhoenix.setup",      // explicit setup call in application.ex
            "OpentelemetryBandit.setup",       // explicit setup call in application.ex
            "OpentelemetryEcto.setup",         // explicit setup call in application.ex
            "config :opentelemetry, :processors", // exporter pipeline config stanza
            "OpenTelemetry.Tracer.with_span",  // manual span creation
            "OpenTelemetry.Tracer.start_span", // manual span creation
            ":otel_tracer.with_span",          // Erlang-style manual span creation
            "OTEL_TRACES_EXPORTER"),

        _ => false
    };

    private static bool DetectMetrics(string content, string language) => language switch
    {
        "C#" => ContainsAny(content,
            "AddMeter", "AddMetrics", "WithMetrics",
            "OTEL_METRICS_EXPORTER"),

        "Go" => ContainsAny(content,
            "go.opentelemetry.io/otel/metric", "sdkmetric",
            "OTEL_METRICS_EXPORTER"),

        "JavaScript" or "TypeScript" => ContainsAny(content,
            "@opentelemetry/sdk-metrics", "metrics.getMeter",
            "OTEL_METRICS_EXPORTER"),

        "Python" => ContainsAny(content,
            "MeterProvider", "metrics.get_meter",
            "opentelemetry.metrics", "OTEL_METRICS_EXPORTER"),

        "Java" => ContainsAny(content,
            "SdkMeterProvider", "getMeter",
            "OTEL_METRICS_EXPORTER"),

        "Ruby" => ContainsAny(content,
            "OpenTelemetry::Metrics", "meter_provider",
            "OTEL_METRICS_EXPORTER"),

        // Elixir OTel metrics:
        //   The presence of Telemetry.Metrics (Phoenix's internal measurement bus) is NOT
        //   sufficient — those events stay in-process unless a bridge exports them to OTel.
        //   Only flag true when the OTel-specific bridge package or exporter env var is present.
        //   telemetry_metrics_prometheus is intentionally excluded: it targets Prometheus, not OTel.
        "Elixir" => ContainsAny(content,
            "opentelemetry_telemetry_metrics", // OTel bridge for Telemetry.Metrics events
            "OTEL_METRICS_EXPORTER"),          // explicit exporter env var

        _ => false
    };

    private static bool DetectLogs(string content, string language) => language switch
    {
        "C#" => ContainsAny(content,
            "AddOpenTelemetryLogger",   // explicit logger extension method
            "WithLogging",              // .AddOpenTelemetry().WithLogging()
            "OpenTelemetry.Logs",       // using OpenTelemetry.Logs; / .Logging.AddOpenTelemetry(
            "OTEL_LOGS_EXPORTER"),

        "Go" => ContainsAny(content,
            "go.opentelemetry.io/otel/log", "sdklog",
            "OTEL_LOGS_EXPORTER"),

        "JavaScript" or "TypeScript" => ContainsAny(content,
            "@opentelemetry/sdk-logs", "logs.getLogger",
            "OTEL_LOGS_EXPORTER"),

        "Python" => ContainsAny(content,
            "LoggerProvider", "logs.get_logger",
            "opentelemetry.sdk.logs", "OTEL_LOGS_EXPORTER"),

        "Java" => ContainsAny(content,
            "SdkLoggerProvider", "getLogger",
            "OTEL_LOGS_EXPORTER"),

        "Ruby" => ContainsAny(content,
            "OpenTelemetry::Logs", "logger_provider",
            "OTEL_LOGS_EXPORTER"),

        // Elixir OTel logs:
        //   OTel log export is the least mature pillar in the Elixir ecosystem.
        //   opentelemetry_logger_metadata injects trace/span IDs into Logger metadata for
        //   log correlation — the most common pattern. Full log export via the OTel Logs SDK
        //   is rare; we accept the env var as evidence of explicit intent.
        "Elixir" => ContainsAny(content,
            "opentelemetry_logger_metadata",  // trace-context injection into Logger metadata
            "OTEL_LOGS_EXPORTER"),            // explicit exporter env var

        _ => false
    };

    private static bool ContainsAny(string content, params string[] patterns) =>
        patterns.Any(p => content.Contains(p, StringComparison.OrdinalIgnoreCase));
}
