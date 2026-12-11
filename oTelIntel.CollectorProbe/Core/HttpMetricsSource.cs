namespace oTelIntel.CollectorProbe.Core;

public interface IMetricsSource
{
    Task<Result<string>> FetchAsync(Uri endpoint, CancellationToken cancellationToken);
}

/// <summary>
/// Fetches the Prometheus text from the collector. No retry policy: the probe loop polls
/// repeatedly anyway, so a failed scrape is recorded and the next poll is the retry.
/// </summary>
public sealed class HttpMetricsSource(HttpClient httpClient) : IMetricsSource
{
    public async Task<Result<string>> FetchAsync(Uri endpoint, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClient.GetAsync(endpoint, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return Result<string>.Failure($"HTTP {(int)response.StatusCode} {response.ReasonPhrase} from {endpoint}");

            return Result<string>.Success(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (HttpRequestException ex)
        {
            return Result<string>.Failure($"Could not reach {endpoint}: {ex.Message}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<string>.Failure($"Timed out after {httpClient.Timeout.TotalSeconds:0}s waiting for {endpoint}");
        }
    }
}
