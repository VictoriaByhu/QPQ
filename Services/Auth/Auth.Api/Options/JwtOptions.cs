using System.ComponentModel.DataAnnotations;

namespace Auth.Api.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required] public string Issuer { get; set; } = string.Empty;
    [Required] public string Audience { get; set; } = string.Empty;

    /// <summary>HMAC-SHA256 key, at least 32 bytes. Comes from the AppHost secret parameter <c>jwt-signing-key</c>.</summary>
    [Required, MinLength(32)] public string SigningKey { get; set; } = string.Empty;

    [Range(1, 60)] public int AccessTokenMinutes { get; set; } = 15;
    [Range(1, 30)] public int RefreshTokenDays { get; set; } = 7;
}

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>Base address used in the links of verification and reset emails.</summary>
    public string PublicBaseUrl { get; set; } = "https://localhost:7210";

    public string OutboxDirectory { get; set; } = "App_Data/mails";
}

public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public string AdminEmail { get; set; } = "alice.admin@qpq.local";

    /// <summary>Password of the seeded users. Comes from the AppHost secret parameter <c>auth-seed-password</c>; without it nothing is seeded.</summary>
    public string? Password { get; set; }
}
