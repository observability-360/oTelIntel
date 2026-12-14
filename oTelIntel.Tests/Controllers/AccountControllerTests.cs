using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using oTelIntel.Auth;
using oTelIntel.Controllers;
using oTelIntel.ViewModels;

namespace oTelIntel.Tests.Controllers;

public class AccountControllerTests
{
    // ── Test doubles (hand-rolled, matching the no-Moq style of this project) ──

    private sealed class StubAuthenticator(bool result, string username = "admin", bool configured = true) : IAdminAuthenticator
    {
        public bool IsConfigured { get; } = configured;
        public string Username { get; } = username;
        public bool Validate(string u, string p) => result;
    }

    private sealed class StubThrottle : ILoginThrottle
    {
        public bool Blocked;
        public int Failures;
        public int Resets;
        public bool IsBlocked(string key) => Blocked;
        public void RecordFailure(string key) => Failures++;
        public void Reset(string key) => Resets++;
    }

    private sealed class RecordingAuthService : IAuthenticationService
    {
        public ClaimsPrincipal? SignedInPrincipal;
        public bool SignedOut;

        public Task SignInAsync(HttpContext c, string? s, ClaimsPrincipal p, AuthenticationProperties? props)
        { SignedInPrincipal = p; return Task.CompletedTask; }

        public Task SignOutAsync(HttpContext c, string? s, AuthenticationProperties? props)
        { SignedOut = true; return Task.CompletedTask; }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext c, string? s) =>
            Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext c, string? s, AuthenticationProperties? p) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext c, string? s, AuthenticationProperties? p) => Task.CompletedTask;
    }

    /// <summary>Minimal IUrlHelper whose IsLocalUrl mirrors the framework's local-URL rule.</summary>
    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
    }

    private sealed class FakeUrlHelper(ActionContext context) : IUrlHelper
    {
        public ActionContext ActionContext { get; } = context;
        public bool IsLocalUrl(string? url) =>
            !string.IsNullOrEmpty(url) &&
            ((url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'))) ||
             (url.Length > 1 && url[0] == '~' && url[1] == '/'));
        public string? Action(UrlActionContext a) => "/";
        public string? Content(string? c) => c;
        public string? Link(string? n, object? v) => "/";
        public string? RouteUrl(UrlRouteContext r) => "/";
    }

    private static (AccountController controller, RecordingAuthService auth) Build(
        IAdminAuthenticator authenticator,
        ILoginThrottle throttle,
        bool authenticatedUser = false,
        ILogger<AccountController>? logger = null)
    {
        var auth = new RecordingAuthService();
        var services = new ServiceCollection();
        services.AddSingleton<IAuthenticationService>(auth);
        services.AddSingleton<ITempDataProvider>(new FakeTempDataProvider());
        services.AddSingleton<ITempDataDictionaryFactory, TempDataDictionaryFactory>();

        var identity = authenticatedUser
            ? new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "admin") }, "Cookies")
            : new ClaimsIdentity();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
            User = new ClaimsPrincipal(identity)
        };
        httpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.7");

        var actionContext = new ActionContext(httpContext, new RouteData(), new ControllerActionDescriptor());
        var controller = new AccountController(authenticator, throttle, logger ?? NullLogger<AccountController>.Instance)
        {
            ControllerContext = new ControllerContext(actionContext),
            Url = new FakeUrlHelper(actionContext)
        };
        return (controller, auth);
    }

    // ── Login (GET) ──

    [Fact]
    public void LoginGet_WhenAnonymous_ReturnsLoginView()
    {
        var (controller, _) = Build(new StubAuthenticator(true), new StubThrottle());

        var result = controller.Login(returnUrl: null);

        result.Should().BeOfType<ViewResult>()
            .Which.Model.Should().BeOfType<LoginViewModel>();
    }

    [Fact]
    public void LoginGet_WhenAlreadyAuthenticated_RedirectsHome()
    {
        var (controller, _) = Build(new StubAuthenticator(true), new StubThrottle(), authenticatedUser: true);

        var result = controller.Login(returnUrl: null);

        result.Should().BeOfType<RedirectToActionResult>()
            .Which.ControllerName.Should().Be("Home");
    }

    [Fact]
    public void LoginGet_WhenLoginDisabled_RedirectsHomeWithoutShowingForm()
    {
        var (controller, _) = Build(new StubAuthenticator(false, configured: false), new StubThrottle());

        var result = controller.Login(returnUrl: null);

        result.Should().BeOfType<RedirectToActionResult>()
            .Which.ControllerName.Should().Be("Home");
    }

    [Fact]
    public void LoginGet_WhenLoginDisabled_HonoursLocalReturnUrl()
    {
        var (controller, _) = Build(new StubAuthenticator(false, configured: false), new StubThrottle());

        var result = controller.Login(returnUrl: "/Clusters");

        result.Should().BeOfType<LocalRedirectResult>()
            .Which.Url.Should().Be("/Clusters");
    }

    // ── Login (POST) ──

    [Fact]
    public async Task LoginPost_WithValidCredentials_SignsInWithAdminClaimsAndRedirectsHome()
    {
        var (controller, auth) = Build(new StubAuthenticator(true), new StubThrottle());

        var result = await controller.Login(new LoginViewModel { Username = "admin", Password = "pw" }, null);

        auth.SignedInPrincipal.Should().NotBeNull();
        auth.SignedInPrincipal!.Identity!.Name.Should().Be("admin");
        auth.SignedInPrincipal.IsInRole("admin").Should().BeTrue();
        result.Should().BeOfType<RedirectToActionResult>()
            .Which.ControllerName.Should().Be("Home");
    }

    [Fact]
    public async Task LoginPost_WithInvalidCredentials_DoesNotSignInAndRecordsFailure()
    {
        var throttle = new StubThrottle();
        var (controller, auth) = Build(new StubAuthenticator(false), throttle);

        var result = await controller.Login(new LoginViewModel { Username = "admin", Password = "bad" }, null);

        auth.SignedInPrincipal.Should().BeNull();
        throttle.Failures.Should().Be(1);
        result.Should().BeOfType<ViewResult>();
        controller.ModelState.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task LoginPost_WithInvalidCredentials_LogsWarningWithIpButNotUsername()
    {
        // A mistyped password often lands in the username field, so the username is never logged.
        const string username = "probably-a-password";
        var logger = new FakeLogger<AccountController>();
        var (controller, _) = Build(new StubAuthenticator(false), new StubThrottle(), logger: logger);

        await controller.Login(new LoginViewModel { Username = username, Password = "bad" }, null);

        var record = logger.Collector.GetSnapshot().Should().ContainSingle(r => r.Level == LogLevel.Warning).Subject;
        record.Message.Should().Contain("203.0.113.7").And.NotContain(username);
        record.StructuredState!.Select(kv => kv.Value).Should().NotContain(username);
    }

    [Fact]
    public async Task LoginPost_WhenThrottled_DoesNotEvaluateCredentials()
    {
        var throttle = new StubThrottle { Blocked = true };
        var (controller, auth) = Build(new StubAuthenticator(true), throttle);

        var result = await controller.Login(new LoginViewModel { Username = "admin", Password = "pw" }, null);

        auth.SignedInPrincipal.Should().BeNull();
        result.Should().BeOfType<ViewResult>();
        controller.ModelState.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task LoginPost_WithInvalidModelState_ReturnsViewWithoutAuthenticating()
    {
        var (controller, auth) = Build(new StubAuthenticator(true), new StubThrottle());
        controller.ModelState.AddModelError("Username", "Required");

        var result = await controller.Login(new LoginViewModel(), null);

        auth.SignedInPrincipal.Should().BeNull();
        result.Should().BeOfType<ViewResult>();
    }

    [Fact]
    public async Task LoginPost_WithLocalReturnUrl_RedirectsThere()
    {
        var (controller, _) = Build(new StubAuthenticator(true), new StubThrottle());

        var result = await controller.Login(
            new LoginViewModel { Username = "admin", Password = "pw" }, "/Clusters");

        result.Should().BeOfType<LocalRedirectResult>()
            .Which.Url.Should().Be("/Clusters");
    }

    [Fact]
    public async Task LoginPost_WithNonLocalReturnUrl_RedirectsHomeNotExternal()
    {
        var (controller, _) = Build(new StubAuthenticator(true), new StubThrottle());

        var result = await controller.Login(
            new LoginViewModel { Username = "admin", Password = "pw" }, "https://evil.example.com");

        result.Should().BeOfType<RedirectToActionResult>()
            .Which.ControllerName.Should().Be("Home");
    }

    // ── Logout ──

    [Fact]
    public async Task Logout_SignsOutAndRedirectsToLogin()
    {
        var (controller, auth) = Build(new StubAuthenticator(true), new StubThrottle(), authenticatedUser: true);

        var result = await controller.Logout();

        auth.SignedOut.Should().BeTrue();
        result.Should().BeOfType<RedirectToActionResult>()
            .Which.ActionName.Should().Be("Login");
    }
}
