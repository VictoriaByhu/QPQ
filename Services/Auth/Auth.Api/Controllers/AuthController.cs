using Auth.Api.Contracts;
using Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Platform.Security;

namespace Auth.Api.Controllers;

/// <summary>Автентифікація: реєстрація, вхід, refresh token, підтвердження email, відновлення пароля.</summary>
[ApiController]
[Route("auth")]
[Produces("application/json")]
public sealed class AuthController(AuthService auth, IConfiguration configuration, IWebHostEnvironment environment, MockEmailService? mailbox = null) : ControllerBase
{
    public const string RefreshCookie = "refreshToken";

    /// <summary>Реєстрація: роль User призначається автоматично, на email надсилається лист підтвердження.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<UserDto>> Register(RegisterRequest request, CancellationToken ct)
    {
        var user = await auth.RegisterAsync(request, ct);
        return Created($"/users/{user.Id}", user);
    }

    /// <summary>Вхід: access token у тілі відповіді, refresh token — в HttpOnly cookie. Непідтверджений email -> 403.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var pair = await auth.LoginAsync(request, Ip, ct);
        SetRefreshCookie(pair.RefreshToken);
        return pair.Response;
    }

    /// <summary>Новий access token за refresh token із cookie (rotation: старий refresh token відкликається).</summary>
    [HttpPost("refresh-token")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> RefreshToken(CancellationToken ct)
    {
        var pair = await auth.RefreshAsync(Request.Cookies[RefreshCookie], Ip, ct);
        SetRefreshCookie(pair.RefreshToken);
        return pair.Response;
    }

    /// <summary>Відкликати refresh token (з тіла або cookie).</summary>
    [HttpPost("revoke-token")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeToken(RevokeTokenRequest? request, CancellationToken ct)
    {
        await auth.RevokeAsync(request?.Token ?? Request.Cookies[RefreshCookie], Ip, User.GetUserId()!, User.HasRole(Roles.Admin), ct);
        return NoContent();
    }

    /// <summary>Вихід: відкликає refresh token із cookie й видаляє cookie.</summary>
    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (Request.Cookies[RefreshCookie] is { Length: > 0 } token)
            await auth.RevokeAsync(token, Ip, User.GetUserId()!, User.HasRole(Roles.Admin), ct);

        Response.Cookies.Delete(RefreshCookie, new CookieOptions { Path = "/auth" });
        return NoContent();
    }

    /// <summary>Підтвердити email за одноразовим токеном із листа.</summary>
    [HttpPost("verify-email")]
    [AllowAnonymous]
    public async Task<ActionResult<MessageResponse>> VerifyEmail(VerifyEmailRequest request, CancellationToken ct)
    {
        await auth.VerifyEmailAsync(request, ct);
        return new MessageResponse("Email confirmed. You can sign in now.");
    }

    /// <summary>Повторно надіслати лист підтвердження (відповідь однакова, чи існує email).</summary>
    [HttpPost("resend-verification")]
    [AllowAnonymous]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ResendVerification(ResendVerificationRequest request, CancellationToken ct)
    {
        await auth.ResendVerificationAsync(request.Email, ct);
        return Accepted(new MessageResponse("If the account exists and is not confirmed, a new email has been sent."));
    }

    /// <summary>Запит на скидання пароля: лист із одноразовим токеном (відповідь однакова, чи існує email).</summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(request.Email, ct);
        return Accepted(new MessageResponse("If the account exists, a password reset email has been sent."));
    }

    /// <summary>Скинути пароль за токеном із листа; усі refresh tokens користувача відкликаються.</summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<ActionResult<MessageResponse>> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(request, Ip, ct);
        return new MessageResponse("Password has been reset. Sign in with the new password.");
    }

    /// <summary>Змінити пароль (потрібен поточний); refresh tokens відкликаються.</summary>
    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(User.GetUserId()!, request, Ip, ct);
        Response.Cookies.Delete(RefreshCookie, new CookieOptions { Path = "/auth" });
        return NoContent();
    }

    /// <summary>Лише Development: вміст mock-скриньки (токени підтвердження й скидання пароля для Postman).</summary>
    [HttpGet("dev/outbox")]
    [AllowAnonymous]
    [ApiExplorerSettings(IgnoreApi = true)]
    public ActionResult<IReadOnlyList<EmailMessage>> Outbox([FromQuery] string? to)
    {
        if (!environment.IsDevelopment() || !configuration.GetValue("Auth:ExposeDevOutbox", false) || mailbox is null)
            return NotFound();

        return Ok(mailbox.Outbox
            .Where(m => to is null || string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m => m.SentAt).ToList());
    }

    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    /// <summary>
    /// Refresh token — лише в HttpOnly cookie: JavaScript сторінки не може його прочитати, тому XSS не викраде довгоживучий токен
    /// (на відміну від localStorage). SameSite=Strict обмежує надсилання cookie з чужих сайтів, Path=/auth — лише до auth-endpoints.
    /// </summary>
    private void SetRefreshCookie(GeneratedRefreshToken token) =>
        Response.Cookies.Append(RefreshCookie, token.Token, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/auth",
            Expires = token.ExpiresAt
        });
}
