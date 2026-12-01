using Duende.IdentityServer.Models;

namespace Platform.IdentityServer;

/// <summary>
/// Конфігурація OAuth 2.0 / OIDC (Лаб. 09, частина 2). Ресурси відповідають мікросервісам QPQ, а scopes — схемі
/// "&lt;ресурс&gt;.read" / "&lt;ресурс&gt;.write", яку сервіси перетворюють на permissions (див. PermissionResolver.FromScope).
/// Сидиться в базу IdentityServerDb (ConfigurationDbContext) при старті.
/// </summary>
public static class Config
{
    // Секрети нижче — лише для локальної розробки; у реальному середовищі їх беруть із User Secrets / Key Vault.
    public const string PostmanSecret = "postman-dev-secret";
    public const string AggregatorSecret = "aggregator-dev-secret";

    public static IEnumerable<IdentityResource> IdentityResources =>
    [
        new IdentityResources.OpenId(),
        new IdentityResources.Profile(),
        new IdentityResources.Email(),
        new IdentityResource("roles", "User roles", ["role"])
    ];

    public static IEnumerable<ApiScope> ApiScopes =>
    [
        new("catalog.read", "Read the skill catalog"),
        new("catalog.write", "Create, update and delete catalog entries"),
        new("userskills.read", "Read user skills"),
        new("userskills.write", "Create, update and approve user skills"),
        new("matches.read", "Read matches"),
        new("matches.write", "Generate and manage matches"),
        new("payments.read", "Read payments"),
        new("payments.write", "Process and refund payments")
    ];

    /// <summary>ApiResource задає значення claim "aud" — саме його перевіряє кожен мікросервіс.</summary>
    public static IEnumerable<ApiResource> ApiResources =>
    [
        new ApiResource("catalog-api", "Catalog API") { Scopes = { "catalog.read", "catalog.write" } },
        new ApiResource("userskills-api", "UserSkills API") { Scopes = { "userskills.read", "userskills.write" } },
        new ApiResource("matching-api", "Matching API") { Scopes = { "matches.read", "matches.write" } },
        new ApiResource("payments-api", "Payments API") { Scopes = { "payments.read", "payments.write" } }
    ];

    private static readonly string[] AllApiScopes =
        ["catalog.read", "catalog.write", "userskills.read", "userskills.write", "matches.read", "matches.write",
         "payments.read", "payments.write"];

    private static readonly int[] SwaggerPorts = [5000, 5241, 5242, 5243, 5244, 5245];

    public static IEnumerable<Client> Clients =>
    [
        // Postman: Authorization Code (з PKCE) — інтерактивний вхід користувача.
        new Client
        {
            ClientId = "postman",
            ClientName = "Postman",
            AllowedGrantTypes = GrantTypes.Code,
            RequirePkce = true,
            ClientSecrets = { new Secret(PostmanSecret.Sha256()) },
            RedirectUris = { "https://oauth.pstmn.io/v1/callback", "https://oauth.pstmn.io/v1/browser-callback" },
            PostLogoutRedirectUris = { "https://oauth.pstmn.io/v1/callback" },
            AllowOfflineAccess = true,
            AllowedScopes = ["openid", "profile", "email", "roles", .. AllApiScopes]
        },

        // Aggregator: Client Credentials — сервіс-до-сервісу, без користувача (в токені немає "sub").
        new Client
        {
            ClientId = "aggregator_service",
            ClientName = "QPQ Aggregator",
            AllowedGrantTypes = GrantTypes.ClientCredentials,
            ClientSecrets = { new Secret(AggregatorSecret.Sha256()) },
            AllowedScopes = ["catalog.read", "userskills.read", "matches.read"]
        },

        // Swagger UI: публічний клієнт (без секрету), Authorization Code + PKCE.
        new Client
        {
            ClientId = "swagger",
            ClientName = "Swagger UI",
            AllowedGrantTypes = GrantTypes.Code,
            RequireClientSecret = false,
            RequirePkce = true,
            RedirectUris = [.. SwaggerPorts.Select(p => $"http://localhost:{p}/swagger/oauth2-redirect.html")],
            AllowedCorsOrigins = [.. SwaggerPorts.Select(p => $"http://localhost:{p}")],
            AllowedScopes = ["openid", "profile", .. AllApiScopes]
        }
    ];
}
