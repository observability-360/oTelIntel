using System.Net;
using System.Net.Sockets;
using System.Text;

namespace oTelIntel.Tests.Services;

/// <summary>
/// A plain-HTTP stand-in for the Kubernetes API server, enough for one verification run: it lists
/// a collector Service and its running pod, and serves Prometheus text through the service proxy.
/// Like a real token-authenticated cluster, every request without the expected bearer token is
/// answered 401; <see cref="ProxyStatus"/> forces a status for the proxy path alone.
/// </summary>
internal sealed class FakeKubernetesApiServer : IDisposable
{
    public const string Namespace = "otel-demo";
    public const string CollectorService = "otel-collector";

    private const string MetricsText =
        "otelcol_receiver_accepted_spans_total{receiver=\"otlp\"} 5\n";

    private readonly HttpListener _listener = new();
    private readonly string _token;

    public FakeKubernetesApiServer(string token)
    {
        _token = token;
        Port = FreePort();
        _listener.Prefixes.Add($"http://localhost:{Port}/");
        _listener.Start();
        _ = ServeAsync();
    }

    public int Port { get; }

    /// <summary>When set, the service proxy answers with this status even to an authenticated request.</summary>
    public HttpStatusCode? ProxyStatus { get; set; }

    public int ProxyRequestCount { get; private set; }

    public string Kubeconfig() => $"""
        apiVersion: v1
        kind: Config
        clusters:
        - name: fake
          cluster:
            server: http://localhost:{Port}
        users:
        - name: tester
          user:
            token: {_token}
        contexts:
        - name: ctx
          context:
            cluster: fake
            user: tester
            namespace: {Namespace}
        current-context: ctx
        """;

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }

            var (status, body) = Route(context.Request);
            var bytes = Encoding.UTF8.GetBytes(body);
            context.Response.StatusCode = (int)status;
            context.Response.ContentType = body.StartsWith('{') ? "application/json" : "text/plain";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        }
    }

    private (HttpStatusCode Status, string Body) Route(HttpListenerRequest request)
    {
        var path = request.Url!.AbsolutePath;
        var isProxy = path.EndsWith("/proxy/metrics", StringComparison.Ordinal);
        if (isProxy) ProxyRequestCount++;

        if (request.Headers["Authorization"] != $"Bearer {_token}")
            return (HttpStatusCode.Unauthorized, """{"kind":"Status","apiVersion":"v1","status":"Failure","code":401}""");

        if (isProxy)
            return ProxyStatus is { } forced ? (forced, "") : (HttpStatusCode.OK, MetricsText);

        if (path == $"/api/v1/namespaces/{Namespace}/services")
            return (HttpStatusCode.OK, """
                {"kind":"ServiceList","apiVersion":"v1","metadata":{},"items":[
                  {"metadata":{"name":"otel-collector"},"spec":{"selector":{"app":"otel-collector"}}}]}
                """);

        if (path == $"/api/v1/namespaces/{Namespace}/pods")
            return (HttpStatusCode.OK, """
                {"kind":"PodList","apiVersion":"v1","metadata":{},"items":[
                  {"metadata":{"name":"otel-collector-abc"},"status":{"phase":"Running","podIP":"10.0.0.5"}}]}
                """);

        if (path.EndsWith("/log", StringComparison.Ordinal))
            return (HttpStatusCode.OK, "");

        return (HttpStatusCode.NotFound, """{"kind":"Status","apiVersion":"v1","status":"Failure","code":404}""");
    }

    public void Dispose()
    {
        _listener.Stop();
        _listener.Close();
    }
}
