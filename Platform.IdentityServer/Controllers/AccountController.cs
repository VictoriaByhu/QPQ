using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Platform.IdentityServer.Models;

namespace Platform.IdentityServer.Controllers;

public class AccountController(
    SignInManager<ApplicationUser> signInManager,
    IIdentityServerInteractionService interaction) : Controller
{
    [HttpGet]
    public IActionResult Login(string? returnUrl)
    {
        ViewBag.ReturnUrl = returnUrl;
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(string username, string password, string? returnUrl)
    {
        ViewBag.ReturnUrl = returnUrl;

        var result = await signInManager.PasswordSignInAsync(username, password, isPersistent: false, lockoutOnFailure: false);
        if (result.Succeeded)
        {
            if (!string.IsNullOrEmpty(returnUrl) && (interaction.IsValidReturnUrl(returnUrl) || Url.IsLocalUrl(returnUrl)))
                return Redirect(returnUrl);

            return Redirect("~/");
        }

        ViewBag.Error = "Invalid username or password.";
        return View();
    }

    [HttpGet]
    public IActionResult Logout(string? logoutId)
    {
        ViewBag.LogoutId = logoutId;
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LogoutConfirm(string? logoutId)
    {
        await signInManager.SignOutAsync();
        var logoutContext = await interaction.GetLogoutContextAsync(logoutId);

        if (!string.IsNullOrEmpty(logoutContext?.PostLogoutRedirectUri))
            return Redirect(logoutContext.PostLogoutRedirectUri);

        return Redirect("~/");
    }
}