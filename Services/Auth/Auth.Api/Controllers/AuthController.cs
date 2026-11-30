using System.Text;
using Auth.Api.Contracts;
using Auth.Api.Data;
using Auth.Api.Options;
using Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Platform.Security;

namespace Auth.Api.Controllers;

[ApiController]
[Route("auth")]
[Produces("application/json")]
public sealed class AuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    IJwtTokenService jwt,
    RefreshTokenService refreshTokens,
    IEmailSender email,
    IOptions<EmailOptions> emailOptions,
    TimeProvider clock,
    ILogger<AuthController> logger) : ControllerBase
{
    /// <summary>Creates a user with the User role and sends the email confirmation link.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType<RegisterResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        var user = new ApplicationUser
        {
            UserName = string.IsNullOrWhiteSpace(request.UserName) ? request.Email : request.UserName,
            Email = request.Email,
            DisplayName = request.DisplayName
        };

        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
            return IdentityProblem(created);

        await users.AddToRoleAsync(user, AppRoles.User);
        await SendConfirmationAsync(user, ct);
        logger.LogInformation("User {UserId} registered", user.Id);

        return Created($"/users/{user.Id}",
            new RegisterResponse(user.Id, request.Email, "Registered. Confirm the email with the link we sent before logging in."));
    }

    /// <summary>Confirms the email: the link from the email (GET) or the same values in a body (POST).</summary>
    [HttpGet("verify-email")]
    [AllowAnonymous]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<IActionResult> VerifyEmailFromLink([FromQuery] string userId, [FromQuery] string token)
        => VerifyEmail(new VerifyEmailRequest(userId, token));

    [HttpPost("verify-email")]
    [AllowAnonymous]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest request)
    {
        var user = await users.FindByIdAsync(request.UserId);
        if (user is null || DecodeToken(request.Token) is not { } token)
            return Problem(statusCode: 400, title: "Invalid verification link");

        var result = await users.ConfirmEmailAsync(user, token);
        return result.Succeeded
            ? Ok(new MessageResponse("Email confirmed. You can log in now."))
            : Problem(statusCode: 400, title: "Invalid or expired verification link");
    }

    /// <summary>Sends the confirmation link again. The answer is the same whether or not the email is known.</summary>
    [HttpPost("resend-verification")]
    [AllowAnonymous]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ResendVerification(EmailRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is { EmailConfirmed: false })
            await SendConfirmationAsync(user, ct);

        return Accepted(new MessageResponse("If the email is registered and not confirmed yet, a new link was sent."));
    }

    /// <summary>Logs in by email or user name: the access token in the body, the refresh token in an HttpOnly cookie.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Login) ?? await users.FindByNameAsync(request.Login);
        if (user is null)
            return Problem(statusCode: 401, title: "Invalid login or password");

        // lockoutOnFailure counts failures; RequireConfirmedEmail turns an unconfirmed account into IsNotAllowed.
        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
            return Problem(statusCode: 403, title: "Account is locked", detail: "Too many failed attempts. Try again later.");
        if (result.IsNotAllowed)
            return Problem(statusCode: 403, title: "Email is not confirmed", detail: "Confirm the email before logging in.");
        if (!result.Succeeded)
            return Problem(statusCode: 401, title: "Invalid login or password");

        return Ok(await IssueTokensAsync(user, ct));
    }

    /// <summary>Rotates the refresh token from the cookie and returns a new access token.</summary>
    [HttpPost("refresh-token")]
    [AllowAnonymous]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RefreshToken(CancellationToken ct)
    {
        var presented = RefreshCookie.Read(Request);
        if (string.IsNullOrEmpty(presented))
            return Problem(statusCode: 401, title: "Refresh token cookie is missing");

        var rotation = await refreshTokens.RotateAsync(presented, HttpContext.ClientIp(), ct);
        if (rotation.Failure != RefreshFailure.None || rotation.User is null || rotation.Token is null)
        {
            RefreshCookie.Delete(Response);
            return Problem(statusCode: 401, title: "Invalid refresh token", detail: rotation.Failure switch
            {
                RefreshFailure.Reused => "The token was already used. All tokens issued after it are revoked; log in again.",
                RefreshFailure.Expired => "The refresh token has expired.",
                RefreshFailure.Revoked => "The refresh token was revoked.",
                _ => "The refresh token is unknown."
            });
        }

        if (await users.IsLockedOutAsync(rotation.User))
            return Problem(statusCode: 403, title: "Account is locked");

        var roles = await users.GetRolesAsync(rotation.User);
        var access = jwt.GenerateAccessToken(rotation.User, roles);
        RefreshCookie.Write(Response, rotation.Token.Token, ExpiresAt());
        return Ok(ToResponse(rotation.User, roles, access));
    }

    /// <summary>Revokes a refresh token of the caller (or of anyone, for an admin); without a body, the one in the cookie.</summary>
    [HttpPost("revoke-token")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RevokeToken([FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] RevokeTokenRequest? request, CancellationToken ct)
    {
        var cookieToken = RefreshCookie.Read(Request);
        var token = string.IsNullOrWhiteSpace(request?.RefreshToken) ? cookieToken : request.RefreshToken;
        if (string.IsNullOrWhiteSpace(token))
            return Problem(statusCode: 400, title: "No refresh token to revoke");

        var owner = await refreshTokens.FindOwnerAsync(token, ct);
        if (owner is null)
            return Problem(statusCode: 400, title: "Unknown refresh token");
        if (!IsOwnerOrAdmin(owner))
            return Problem(statusCode: 403, title: "Only the owner or an admin can revoke this token");

        if (await refreshTokens.RevokeAsync(token, HttpContext.ClientIp(), "Revoked by user", ct) is null)
            return Problem(statusCode: 400, title: "The refresh token is not active");

        if (token == cookieToken)
            RefreshCookie.Delete(Response);
        return NoContent();
    }

    /// <summary>Revokes the refresh token of this session and removes the cookie.</summary>
    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var token = RefreshCookie.Read(Request);
        if (!string.IsNullOrEmpty(token) && await refreshTokens.FindOwnerAsync(token, ct) == CallerId)
            await refreshTokens.RevokeAsync(token, HttpContext.ClientIp(), "Logged out", ct);

        RefreshCookie.Delete(Response);
        return NoContent();
    }

    /// <summary>Sends a password reset link. The answer does not reveal whether the email exists.</summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ForgotPassword(EmailRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is { EmailConfirmed: true })
        {
            var token = EncodeToken(await users.GeneratePasswordResetTokenAsync(user));
            var link = $"{BaseUrl}/auth/reset-password?email={Uri.EscapeDataString(request.Email)}&token={token}";
            await email.SendAsync(request.Email, "QPQ: password reset",
                $"Hello, {user.DisplayName}!{Environment.NewLine}{Environment.NewLine}" +
                $"To reset the password, POST /auth/reset-password with this token (valid for 2 hours):{Environment.NewLine}{token}" +
                $"{Environment.NewLine}{Environment.NewLine}Link: {link}", ct);
        }

        return Accepted(new MessageResponse("If the email is registered, a reset link was sent."));
    }

    /// <summary>Sets a new password with the reset token and revokes every refresh token of the user.</summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null || DecodeToken(request.Token) is not { } token)
            return Problem(statusCode: 400, title: "Invalid or expired reset token");

        var result = await users.ResetPasswordAsync(user, token, request.NewPassword);
        if (!result.Succeeded)
            return IdentityProblem(result, "Invalid or expired reset token");

        var revoked = await refreshTokens.RevokeAllAsync(user.Id, HttpContext.ClientIp(), "Password reset", keepToken: null, ct);
        await users.ResetAccessFailedCountAsync(user);
        logger.LogInformation("Password of {UserId} reset; {Count} refresh tokens revoked", user.Id, revoked);
        return Ok(new MessageResponse("Password changed. Log in with the new password."));
    }

    /// <summary>Changes the password of the caller and revokes their other refresh tokens.</summary>
    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        var user = CallerId is { } id ? await users.FindByIdAsync(id) : null;
        if (user is null)
            return Problem(statusCode: 401, title: "Unknown user");

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return IdentityProblem(result);

        var revoked = await refreshTokens.RevokeAllAsync(
            user.Id, HttpContext.ClientIp(), "Password changed", keepToken: RefreshCookie.Read(Request), ct);
        logger.LogInformation("Password of {UserId} changed; {Count} other refresh tokens revoked", user.Id, revoked);
        return Ok(new MessageResponse("Password changed. Other sessions were signed out."));
    }

    private string? CallerId => User.FindFirst(PlatformClaims.Subject)?.Value;

    private bool IsOwnerOrAdmin(string userId) => CallerId == userId || User.IsInRole(AppRoles.Admin);

    private string BaseUrl => emailOptions.Value.PublicBaseUrl.TrimEnd('/');

    private DateTime ExpiresAt() => clock.GetUtcNow().UtcDateTime.AddDays(
        HttpContext.RequestServices.GetRequiredService<IOptions<JwtOptions>>().Value.RefreshTokenDays);

    private async Task<TokenResponse> IssueTokensAsync(ApplicationUser user, CancellationToken ct)
    {
        var roles = await users.GetRolesAsync(user);
        var access = jwt.GenerateAccessToken(user, roles);
        var refresh = await refreshTokens.IssueAsync(user.Id, HttpContext.ClientIp(), ct);
        RefreshCookie.Write(Response, refresh.Token, ExpiresAt());
        return ToResponse(user, roles, access);
    }

    private TokenResponse ToResponse(ApplicationUser user, IEnumerable<string> roles, AccessToken access)
    {
        var expiresIn = (int)Math.Max(0, (access.ExpiresAt - clock.GetUtcNow().UtcDateTime).TotalSeconds);
        return new TokenResponse(access.Token, "Bearer", access.ExpiresAt, expiresIn,
            UserResponse.From(user, roles, clock.GetUtcNow()));
    }

    private async Task SendConfirmationAsync(ApplicationUser user, CancellationToken ct)
    {
        var token = EncodeToken(await users.GenerateEmailConfirmationTokenAsync(user));
        var link = $"{BaseUrl}/auth/verify-email?userId={user.Id}&token={token}";
        await email.SendAsync(user.Email!, "QPQ: confirm your email",
            $"Hello, {user.DisplayName}!{Environment.NewLine}{Environment.NewLine}" +
            $"Confirm your email (the link is valid for 2 hours):{Environment.NewLine}{link}", ct);
    }

    // Identity tokens contain '+', '/' and '='; base64url keeps them intact in a query string.
    private static string EncodeToken(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string? DecodeToken(string token)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private IActionResult IdentityProblem(IdentityResult result, string title = "Request rejected")
    {
        var problem = new ValidationProblemDetails(result.Errors
            .GroupBy(e => e.Code)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = title
        };
        return BadRequest(problem);
    }
}
