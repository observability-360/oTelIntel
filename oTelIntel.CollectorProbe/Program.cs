namespace oTelIntel.CollectorProbe;

internal static class Program
{
    // Per-request ceiling; a slow collector shows as a failed poll rather than stalling the window.
    private static readonly TimeSpan ScrapeTimeout = TimeSpan.FromSeconds(5);

    // A Count Connector endpoint is kilobytes; cap the buffer so a wrong URL can't exhaust memory.
    private const long MaxResponseBytes = 16 * 1024 * 1024;

    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        using var httpClient = new HttpClient
        {
            Timeout = ScrapeTimeout,
            MaxResponseContentBufferSize = MaxResponseBytes
        };

        Application.Run(new MainForm(httpClient));
    }
}
