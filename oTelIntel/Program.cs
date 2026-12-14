using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Npgsql;
using oTelIntel;
using oTelIntel.Auth;
using oTelIntel.Data;
using oTelIntel.Data.Migration;
using oTelIntel.Data.Postgres;
using oTelIntel.Data.SqlServer;
using oTelIntel.Models;
using oTelIntel.Security;
using oTelIntel.Services;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// Console sub-command: generate a PBKDF2 hash for Auth:PasswordHash without a plaintext
// password ever touching configuration. Exits without starting the web host.
if (args is ["hash-password", ..])
{
    string ReadHiddenPassword()
    {
        // Fall back to ReadLine when input is redirected (no interactive console).
        if (Console.IsInputRedirected)
            return Console.ReadLine() ?? string.Empty;

        var buffer = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0) buffer.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }
        return buffer.ToString();
    }

    Console.Write("Password: ");
    var password = ReadHiddenPassword();
    Console.WriteLine();
    Console.WriteLine(AdminPasswordHasher.Hash(password));
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Traces, metrics and logs go over OTLP when OTEL_EXPORTER_OTLP_ENDPOINT is set (the exporter
// reads the other OTEL_EXPORTER_OTLP_* variables itself). Traces and logs also go to the console
// in Development, or when OTLP is off. Metrics never go to the console: a dump every minute is noise.
// Logs written inside a span carry its trace and span ids, so one verification or analysis can be
// followed from start to finish.
// The default Console provider is removed because the OpenTelemetry console exporter already
// writes every log record; keeping both printed each line twice. Debug (Visual Studio's output
// window) and EventSource (dotnet-trace) are added back. The Windows Event Log provider is not.
var useOtlpExporter    = Telemetry.UseOtlpExporter(builder.Configuration);
var useConsoleExporter = Telemetry.UseConsoleExporter(builder.Environment.IsDevelopment(), useOtlpExporter);

builder.Logging.ClearProviders();
builder.Logging.AddDebug();
builder.Logging.AddEventSourceLogger();
builder.Logging.AddOpenTelemetry(logging =>
{
    logging.IncludeFormattedMessage = true;
    logging.IncludeScopes = true;
    if (useConsoleExporter) logging.AddConsoleExporter();
});

var openTelemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(Telemetry.ServiceName))
    .WithTracing(tracing =>
    {
        tracing
            .AddSource(Telemetry.Source.Name)
            .AddAspNetCoreInstrumentation(options =>
                options.Filter = context => Telemetry.IsTracedRequest(context.Request.Path.Value))
            .AddHttpClientInstrumentation()
            // SQL statements under the repository spans for the external stores. SQLite has no
            // instrumentation; its calls show only as the repository spans.
            .AddSqlClientInstrumentation()
            .AddNpgsql();
        if (useConsoleExporter) tracing.AddConsoleExporter();
    })
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation());

if (useOtlpExporter) openTelemetry.UseOtlpExporter();

builder.Services.AddControllersWithViews();
builder.Services.AddAntiforgery();

// ── Authentication & authorization (optional single-admin cookie auth) ─────────
// Login is required only when Auth:Username and Auth:PasswordHash are both set. With neither set the
// app runs open: it is a single-operator utility, and a mandatory login was friction on a local run.
builder.Services.AddOptions<AuthOptions>()
    .Bind(builder.Configuration.GetSection(AuthOptions.SectionName))
    .Validate(
        o => !o.IsPartiallyConfigured,
        "Set both Auth:Username and Auth:PasswordHash to require a login, or neither to run without one.")
    .ValidateOnStart();

var authEnabled = (builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions())
    .IsEnabled;

if (!authEnabled)
    Console.WriteLine(
        "WARNING: Auth:Username and Auth:PasswordHash are not configured. Login is DISABLED and anyone " +
        "who can reach this app can use its stored kubeconfigs. Configure both before exposing it on a network.");

builder.Services.AddSingleton<IAdminAuthenticator, AdminAuthenticator>();
builder.Services.AddSingleton<ILoginThrottle, LoginThrottle>();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath        = "/Account/Login";
        options.AccessDeniedPath = "/Account/Login";
        options.ExpireTimeSpan   = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Cookie.Name      = "oTelIntel.Auth";
        options.Cookie.HttpOnly  = true;
        options.Cookie.SameSite  = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    });

// With login enabled, every endpoint requires auth unless it opts out with [AllowAnonymous].
// With login disabled there is no fallback policy, so every endpoint is open.
builder.Services.AddAuthorization(options =>
{
    if (authEnabled)
        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Data Source=otelIntel.01.db";

// Console sub-command: recovery when the app will not start because the external store is unusable.
// Switches the saved provider back to local SQLite and exits without starting the web host.
if (args is ["storage", "use-sqlite", ..])
{
    StorageStartup.UseSqlite(connectionString);
    Console.WriteLine(
        "Storage set to local SQLite. Start the app normally. Any data written to the external database since " +
        "the switch is not in SQLite.");
    return;
}

// ── Secrets at rest: portable Data Protection (kubeconfig encryption) ───────────
builder.Services.AddOptions<SecretsOptions>()
    .Bind(builder.Configuration.GetSection(SecretsOptions.SectionName))
    .Validate(
        o => builder.Environment.IsDevelopment() || !string.IsNullOrWhiteSpace(o.MasterKey),
        "Secrets:MasterKey must be configured outside Development to protect the key ring at rest.")
    .ValidateOnStart();

var masterKey = builder.Configuration.GetSection(SecretsOptions.SectionName)["MasterKey"];
var masterKeyProtector = new MasterKeyProtector(masterKey);

if (!masterKeyProtector.IsConfigured && builder.Environment.IsDevelopment())
    Console.WriteLine(
        "WARNING: Secrets:MasterKey is not configured. The Data Protection key ring will be " +
        "persisted UNENCRYPTED (Development only). Set Secrets:MasterKey for any non-local run.");

builder.Services.AddSingleton(masterKeyProtector);
builder.Services.AddSingleton(new SqliteXmlRepository(connectionString));
builder.Services.AddSingleton<MasterKeyXmlEncryptor>();

builder.Services.AddDataProtection().SetApplicationName("oTelIntel");
builder.Services.AddOptions<KeyManagementOptions>()
    .Configure<SqliteXmlRepository, MasterKeyXmlEncryptor>((options, repository, encryptor) =>
    {
        options.XmlRepository = repository;
        if (masterKeyProtector.IsConfigured)
            options.XmlEncryptor = encryptor; // unencrypted at rest in Dev when no master key
    });

builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();

// Application data in SQLite or an external database per the saved storage setting. Settings and kubeconfigs
// always stay in local SQLite.
builder.Services.AddStorage(connectionString);

var reposBasePath = builder.Configuration["Repos:BasePath"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "repos");
Directory.CreateDirectory(reposBasePath);
builder.Services.AddSingleton(sp =>
    new RepoAnalysisService(reposBasePath, sp.GetRequiredService<IServiceRepository>(),
        sp.GetRequiredService<ILogger<RepoAnalysisService>>()));
builder.Services.AddHttpClient();
builder.Services.AddSingleton<ClusterVerificationService>();
builder.Services.AddHealthChecks();

var app = builder.Build();

// Initialise the local SQLite schema. It holds the storage setting and kubeconfigs in every mode.
DatabaseInitializer.Initialize(connectionString);

// Console sub-commands: one-off copy of the local data into SQL Server or PostgreSQL. Run after the
// host is built because the saved connection string is decrypted with the app's Data Protection key ring.
if (args is ["migrate-to-sqlserver" or "migrate-to-postgres", ..])
{
    IStorageMigrator migrator = args[0] == "migrate-to-postgres"
        ? new SqliteToPostgresMigrator(connectionString)
        : new SqliteToSqlServerMigrator(connectionString);
    var command = new MigrateCommand(
        app.Services.GetRequiredService<IStorageSettingsRepository>(),
        app.Services.GetRequiredService<StorageConnectionTesters>().For(migrator.Target),
        migrator,
        Console.Out);
    Environment.ExitCode = await command.RunAsync(CancellationToken.None);
    return;
}

// Read the storage setting once, and refuse to start on an external store that is not usable.
var storage = app.Services.GetRequiredService<StorageSelection>();
await StorageStartup.EnsureUsableAsync(
    storage, app.Services.GetRequiredService<StorageConnectionTesters>(), app.Logger, CancellationToken.None);

// Kubeconfig housekeeping. Runs after schema.sql has moved any kubeconfigs into ClusterSecrets.
var clusterSecrets = app.Services.GetRequiredService<IClusterSecretRepository>();

var legacyEncrypted = clusterSecrets.EncryptLegacyPlaintext();
if (legacyEncrypted > 0)
    app.Logger.LogInformation("Encrypted {Count} legacy plaintext kubeconfig(s) at startup.", legacyEncrypted);

// SQLite mode only. On an external store the clusters may not have been migrated yet, and comparing
// against an empty or partial database would delete kubeconfigs that are still needed.
if (!storage.IsExternal)
{
    var existingClusterIds = app.Services.GetRequiredService<IClusterMetadataRepository>().GetAll().Select(c => c.Id).ToList();
    var orphansRemoved = clusterSecrets.DeleteOrphans(existingClusterIds);
    if (orphansRemoved > 0)
        app.Logger.LogInformation("Removed {Count} kubeconfig(s) belonging to deleted clusters.", orphansRemoved);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// OWASP security headers
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("X-Frame-Options", "DENY");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.Append("Permissions-Policy", "geolocation=(), microphone=(), camera=()");
    await next();
});

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// Health probes must stay reachable without authentication.
app.MapHealthChecks("/healthz/live",  new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/healthz/ready", new HealthCheckOptions { Predicate = _ => true  }).AllowAnonymous();

// Static assets (CSS/JS for the login page) must load without authentication.
app.MapStaticAssets().AllowAnonymous();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

// Exposed so integration tests can host the app via WebApplicationFactory<Program>.
public partial class Program;
