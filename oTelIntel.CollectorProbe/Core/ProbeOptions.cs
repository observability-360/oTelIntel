namespace oTelIntel.CollectorProbe.Core;

public sealed record ProbeOptions
{
    public const int MinDurationSeconds = 5;
    public const int MaxDurationSeconds = 3600;
    public const int MinIntervalSeconds = 1;
    public const int MaxIntervalSeconds = 60;

    public Uri Endpoint { get; }
    public TimeSpan Duration { get; }
    public TimeSpan PollInterval { get; }

    /// <summary>One scrape at the start, then one per interval until the duration is reached.</summary>
    public int PollCount => (int)(Duration.Ticks / PollInterval.Ticks) + 1;

    private ProbeOptions(Uri endpoint, TimeSpan duration, TimeSpan pollInterval)
    {
        Endpoint = endpoint;
        Duration = duration;
        PollInterval = pollInterval;
    }

    public static Result<ProbeOptions> Create(string? endpoint, int durationSeconds, int intervalSeconds)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return Result<ProbeOptions>.Failure("Endpoint must be an absolute http:// or https:// URL.");

        // Credentials in the URL would be echoed in the status bar and error messages.
        if (!string.IsNullOrEmpty(uri.UserInfo))
            return Result<ProbeOptions>.Failure("Endpoint must not contain credentials.");

        if (durationSeconds is < MinDurationSeconds or > MaxDurationSeconds)
            return Result<ProbeOptions>.Failure(
                $"Duration must be between {MinDurationSeconds} and {MaxDurationSeconds} seconds.");

        if (intervalSeconds is < MinIntervalSeconds or > MaxIntervalSeconds)
            return Result<ProbeOptions>.Failure(
                $"Poll interval must be between {MinIntervalSeconds} and {MaxIntervalSeconds} seconds.");

        if (intervalSeconds > durationSeconds)
            return Result<ProbeOptions>.Failure("Poll interval must not exceed the duration.");

        return Result<ProbeOptions>.Success(new ProbeOptions(
            uri, TimeSpan.FromSeconds(durationSeconds), TimeSpan.FromSeconds(intervalSeconds)));
    }
}
