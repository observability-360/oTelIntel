using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using oTelIntel.Auth;
using oTelIntel.ViewModels;

namespace oTelIntel.Controllers;

public class AccountController(
    IAdminAuthenticator authenticator,
    ILoginThrottle throttle,
    ILogger<AccountController> logger) : Controller
{
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        // With login disabled there is nothing to sign in to; a bookmarked login page goes straight in.
        if (!authenticator.IsConfigured || User.Identity?.IsAuthenticated == true)
            return RedirectToLocalOrHome(returnUrl);

        ViewData["ReturnUrl"] = returnUrl;
        return View(new LoginViewModel());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;

        if (!ModelState.IsValid)
            return View(model);

        var clientKey = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        if (throttle.IsBlocked(clientKey))
        {
            ModelState.AddModelError(string.Empty, "Too many failed attempts. Please wait a minute and try again.");
            return View(model);
        }

        if (!authenticator.Validate(model.Username, model.Password))
        {
            throttle.RecordFailure(clientKey);
            // The username is deliberately not logged: a password typed into the wrong field would
            // end up in the logs.
            logger.LogWarning("Failed login attempt from {RemoteIp}", clientKey);
            ModelState.AddModelError(string.Empty, "Invalid username or password.");
            return View(model);
        }

        throttle.Reset(clientKey);

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, model.Username),
            new(ClaimTypes.Role, "admin")
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = false });

        return RedirectToLocalOrHome(returnUrl);
    }

    // No [AllowAnonymous]: requires authentication via the global fallback policy.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    /// <summary>Honours a returnUrl only when it is local — guards against open-redirect.</summary>
    private IActionResult RedirectToLocalOrHome(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction("Index", "Home");
}
