using System.Security.Claims;
using Auth.Api.Data;
using Auth.Api.DTOs;
using Auth.Api.Models;
using Auth.Api.Options;
using Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Api.Controllers;

[ApiController]
[Route("auth")]
public class AuthController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    ApplicationDbContext db,
    IJwtTokenService jwtService,
    IEmailService emailService,
    IOptions<JwtSettings> jwtOptions) : ControllerBase
{
    private const string RefreshCookieName = "refreshToken";
    private readonly JwtSettings _jwtSettings = jwtOptions.Value;

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var user = new ApplicationUser
        {
            UserName = request.Username,
            Email = request.Email,
            FullName = request.FullName
        };

        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return BadRequest(result.Errors);

        await userManager.AddToRoleAsync(user, "User");

        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        await emailService.SendEmailAsync(
            user.Email!,
            "Confirm your email",
            $"UserId: {user.Id}\nConfirmation Token: {token}");

        return Ok(new
        {
            Message = "Registration successful. Please verify your email.",
            UserId = user.Id,
            VerificationToken = token // для зручності тестування у dev
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.EmailOrUsername)
                   ?? await userManager.FindByNameAsync(request.EmailOrUsername);

        if (user is null)
            return Unauthorized("Invalid credentials.");

        if (!user.EmailConfirmed)
            return Unauthorized("Email is not confirmed. Please verify your email first.");

        var signInResult = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (signInResult.IsLockedOut)
            return StatusCode(StatusCodes.Status423Locked, "Account is locked due to multiple failed attempts.");

        if (!signInResult.Succeeded)
            return Unauthorized("Invalid credentials.");

        var roles = await userManager.GetRolesAsync(user);
        var accessToken = jwtService.GenerateAccessToken(user, roles);
        var refreshToken = jwtService.GenerateRefreshToken(user.Id);

        db.RefreshTokens.Add(refreshToken);
        await db.SaveChangesAsync();

        SetRefreshTokenCookie(refreshToken.Token, refreshToken.ExpiresAt);

        return Ok(new AuthResponse(
            accessToken,
            DateTime.UtcNow.AddMinutes(_jwtSettings.AccessTokenExpirationMinutes),
            user.Id,
            user.UserName!,
            roles));
    }

    [HttpPost("refresh-token")]
    [AllowAnonymous]
    public async Task<IActionResult> RefreshToken()
    {
        var tokenValue = Request.Cookies[RefreshCookieName];
        if (string.IsNullOrEmpty(tokenValue))
            return Unauthorized("Refresh token is missing.");

        var existingToken = await db.RefreshTokens
            .Include(rt => rt.User)
            .FirstOrDefaultAsync(rt => rt.Token == tokenValue);

        if (existingToken is null || !existingToken.IsActive)
            return Unauthorized("Invalid or expired refresh token.");

        // Token rotation: відкликаємо старий, видаємо новий
        var newRefreshToken = jwtService.GenerateRefreshToken(existingToken.UserId);
        existingToken.RevokedAt = DateTime.UtcNow;
        existingToken.ReplacedByToken = newRefreshToken.Token;

        db.RefreshTokens.Add(newRefreshToken);
        await db.SaveChangesAsync();

        var roles = await userManager.GetRolesAsync(existingToken.User);
        var newAccessToken = jwtService.GenerateAccessToken(existingToken.User, roles);

        SetRefreshTokenCookie(newRefreshToken.Token, newRefreshToken.ExpiresAt);

        return Ok(new AuthResponse(
            newAccessToken,
            DateTime.UtcNow.AddMinutes(_jwtSettings.AccessTokenExpirationMinutes),
            existingToken.User.Id,
            existingToken.User.UserName!,
            roles));
    }

    [HttpPost("revoke-token")]
    [Authorize]
    public async Task<IActionResult> RevokeToken([FromBody] string? token = null)
    {
        var tokenValue = token ?? Request.Cookies[RefreshCookieName];
        if (string.IsNullOrEmpty(tokenValue))
            return BadRequest("Token is required.");

        var existingToken = await db.RefreshTokens.FirstOrDefaultAsync(rt => rt.Token == tokenValue);
        if (existingToken is null || !existingToken.IsActive)
            return NotFound("Active token not found.");

        existingToken.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        return Ok(new { Message = "Token revoked." });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        var tokenValue = Request.Cookies[RefreshCookieName];
        if (!string.IsNullOrEmpty(tokenValue))
        {
            var existingToken = await db.RefreshTokens.FirstOrDefaultAsync(rt => rt.Token == tokenValue);
            if (existingToken is { IsActive: true })
            {
                existingToken.RevokedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
        }

        Response.Cookies.Delete(RefreshCookieName);
        return Ok(new { Message = "Logged out successfully." });
    }

    [HttpPost("verify-email")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request)
    {
        var user = await userManager.FindByIdAsync(request.UserId);
        if (user is null)
            return NotFound("User not found.");

        var result = await userManager.ConfirmEmailAsync(user, request.Token);
        if (!result.Succeeded)
            return BadRequest(result.Errors);

        return Ok(new { Message = "Email verified successfully." });
    }

    [HttpPost("resend-verification")]
    [AllowAnonymous]
    public async Task<IActionResult> ResendVerification([FromBody] ResendVerificationRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
            return Ok(new { Message = "If the email exists, a verification link has been sent." });

        if (user.EmailConfirmed)
            return BadRequest("Email is already confirmed.");

        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        await emailService.SendEmailAsync(
            user.Email!,
            "Confirm your email",
            $"UserId: {user.Id}\nConfirmation Token: {token}");

        return Ok(new { Message = "Verification email sent.", UserId = user.Id, VerificationToken = token });
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
            return Ok(new { Message = "If the email exists, a reset link has been sent." });

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        await emailService.SendEmailAsync(
            user.Email!,
            "Reset your password",
            $"Email: {user.Email}\nReset Token: {token}");

        return Ok(new { Message = "Password reset token sent.", ResetToken = token });
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
            return BadRequest("Invalid request.");

        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
            return BadRequest(result.Errors);

        // Відкликаємо всі активні refresh-токени користувача після скидання пароля
        var activeTokens = await db.RefreshTokens
            .Where(rt => rt.UserId == user.Id && rt.RevokedAt == null && rt.ExpiresAt > DateTime.UtcNow)
            .ToListAsync();

        foreach (var rt in activeTokens)
            rt.RevokedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();

        return Ok(new { Message = "Password reset successful. All sessions revoked." });
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
            return NotFound("User not found.");

        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return BadRequest(result.Errors);

        return Ok(new { Message = "Password changed successfully." });
    }

    private void SetRefreshTokenCookie(string token, DateTime expiresAt)
    {
        Response.Cookies.Append(RefreshCookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Expires = expiresAt
        });
    }
}