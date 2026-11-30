namespace Auth.Api.DTOs;

public record RegisterRequest(string Username, string Email, string Password, string? FullName);
public record LoginRequest(string EmailOrUsername, string Password);
public record VerifyEmailRequest(string UserId, string Token);
public record ResendVerificationRequest(string Email);
public record ForgotPasswordRequest(string Email);
public record ResetPasswordRequest(string Email, string Token, string NewPassword);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record UpdateUserRequest(string? FullName, string? Email, string? PhoneNumber);
public record AssignRoleRequest(string Role);
public record AuthResponse(string AccessToken, DateTime ExpiresAt, string UserId, string Username, IList<string> Roles);