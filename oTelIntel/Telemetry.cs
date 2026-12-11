using System.Diagnostics;

namespace oTelIntel;

/// <summary>
/// The application's own trace source. One per service, registered with OpenTelemetry at startup,
/// so every span the app creates is exported alongside the ASP.NET Core and HttpClient spans.
/// </summary>
public static class Telemetry
{
    public const string ServiceName = "oTelIntel";

    public static readonly ActivitySource Source = new(ServiceName);

    /// <summary>
    /// The standard OpenTelemetry variable. The OTLP exporter reads it (and the other
    /// <c>OTEL_EXPORTER_OTLP_*</c> variables) itself; the app only uses it to decide whether to export.
    /// </summary>
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>
    /// OTLP is on only when an endpoint is configured. Without one the exporter would still try
    /// localhost:4317 and fail on every batch.
    /// </summary>
    public static bool UseOtlpExporter(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]);

    /// <summary>
    /// The console exporter runs in Development, and anywhere OTLP is off, so a deployment
    /// without a collector still shows its telemetry in the pod logs rather than nothing at all.
    /// </summary>
    public static bool UseConsoleExporter(bool isDevelopment, bool useOtlp) => isDevelopment || !useOtlp;

    /// <summary>
    /// Whether an incoming request gets a span. Requests for files (anything with an extension,
    /// such as /css/site.css or /favicon.ico) and Kubernetes health probes (/healthz/*, every few
    /// seconds) are skipped: they say nothing about the app's work and would bury the useful spans.
    /// </summary>
    public static bool IsTracedRequest(string? path) =>
        !Path.HasExtension(path) && !IsHealthProbe(path);

    // Same matching as PathString.StartsWithSegments: whole segments, case-insensitive.
    private static bool IsHealthProbe(string? path) =>
        path is not null &&
        (path.Equals("/healthz", StringComparison.OrdinalIgnoreCase) ||
         path.StartsWith("/healthz/", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Marks <paramref name="activity"/> as failed and records the exception on it. Use where an
    /// exception is caught and handled, so the span still shows what went wrong.
    /// </summary>
    public static void RecordFailure(this Activity? activity, Exception exception, string? description = null)
    {
        if (activity is null) return;
        activity.SetStatus(ActivityStatusCode.Error, description ?? exception.GetType().Name);
        activity.AddException(exception);
    }
}
