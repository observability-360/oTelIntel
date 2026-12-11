using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace oTelIntel.Tests.Startup;

/// <summary>
/// Boots the real Program and creates every controller from its container. MVC does not register
/// controllers in DI, so a missing or mistyped registration in Program.cs compiles fine and only
/// fails when a page is first requested. This catches it in the test run instead.
/// </summary>
public sealed class DependencyWiringTests : IClassFixture<DependencyWiringTests.AppFactory>
{
    private readonly AppFactory _factory;

    public DependencyWiringTests(AppFactory factory) => _factory = factory;

    public static TheoryData<string> ControllerNames()
    {
        var data = new TheoryData<string>();
        foreach (var type in ControllerTypes())
            data.Add(type.Name);
        return data;
    }

    private static IEnumerable<Type> ControllerTypes() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .OrderBy(t => t.Name);

    [Theory]
    [MemberData(nameof(ControllerNames))]
    public void Controller_CanBeCreatedFromContainer(string controllerName)
    {
        var type = ControllerTypes().Single(t => t.Name == controllerName);
        using var scope = _factory.Services.CreateScope();

        var act = () => ActivatorUtilities.CreateInstance(scope.ServiceProvider, type);

        act.Should().NotThrow();
    }

    public sealed class AppFactory : WebApplicationFactory<Program>
    {
        private readonly string _connectionString =
            $"Data Source=DependencyWiringTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        private readonly string _reposPath = Path.Combine(Path.GetTempPath(), $"otelintel-wiring-{Guid.NewGuid():N}");
        private readonly SqliteConnection _keepAlive;

        public AppFactory()
        {
            // A shared in-memory database lives only while a connection is open.
            _keepAlive = new SqliteConnection(_connectionString);
            _keepAlive.Open();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Development skips the Auth/Secrets settings that are mandatory elsewhere.
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
            builder.UseSetting("Repos:BasePath", _reposPath);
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
