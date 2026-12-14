using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using oTelIntel.Auth;

namespace oTelIntel.Tests.Startup;

/// <summary>
/// Boots the real Program in each auth mode. Login is required only when Auth:Username and
/// Auth:PasswordHash are both set; with neither the app is open; with only one it refuses to start.
/// Runs as Production so the Development-only relaxations do not hide a startup failure.
/// </summary>
public sealed class OptionalAuthTests
{
    [Fact]
    public async Task WithoutAuthConfigured_AppStartsAndPagesAreOpen()
    {
        using var factory = new AppFactory(username: null, passwordHash: null);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Home/About");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task WithoutAuthConfigured_LoginPageRedirectsHome()
    {
        using var factory = new AppFactory(username: null, passwordHash: null);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Account/Login");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.Should().Be("/");
    }

    [Fact]
    public async Task WithAuthConfigured_PagesRedirectToLogin()
    {
        using var factory = new AppFactory("admin", AdminPasswordHasher.Hash("pw"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Home/About");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.AbsolutePath.Should().Be("/Account/Login");
    }

    [Theory]
    [InlineData("admin", null)]
    [InlineData(null, "hash")]
    public void WithOnlyOneAuthValue_AppRefusesToStart(string? username, string? passwordHash)
    {
        using var factory = new AppFactory(username, passwordHash);

        var act = () => factory.CreateClient();

        act.Should().Throw<OptionsValidationException>()
            .WithMessage("*Auth:Username and Auth:PasswordHash*");
    }

    private sealed class AppFactory : WebApplicationFactory<Program>
    {
        private readonly string? _username;
        private readonly string? _passwordHash;
        private readonly string _connectionString =
            $"Data Source=OptionalAuthTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        private readonly string _reposPath = Path.Combine(Path.GetTempPath(), $"otelintel-auth-{Guid.NewGuid():N}");
        private readonly SqliteConnection _keepAlive;

        public AppFactory(string? username, string? passwordHash)
        {
            _username = username;
            _passwordHash = passwordHash;
            // A shared in-memory database lives only while a connection is open.
            _keepAlive = new SqliteConnection(_connectionString);
            _keepAlive.Open();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
            builder.UseSetting("Repos:BasePath", _reposPath);
            builder.UseSetting("Secrets:MasterKey", "test-master-key");
            // Set explicitly (even to empty) so a developer's own Auth env vars cannot leak into the test.
            builder.UseSetting("Auth:Username", _username ?? string.Empty);
            builder.UseSetting("Auth:PasswordHash", _passwordHash ?? string.Empty);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            _keepAlive.Dispose();
            try { Directory.Delete(_reposPath, recursive: true); } catch (IOException) { }
        }
    }
}
