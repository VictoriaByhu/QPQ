using Duende.IdentityServer;
using Duende.IdentityServer.Models;

namespace Platform.IdentityServer;

/// <summary>
/// Resources, scopes and clients, seeded into the configuration store at startup (see <see cref="ConfigurationSeeder"/>).
/// Client secrets are not here: they come from AppHost secret parameters.
/// </summary>
public static class Config
{
    public static class Scopes
    {
        public const string SwapsRead = "swaps.read";
        public const string SwapsWrite = "swaps.write";
        public const string SessionsRead = "sessions.read";
        public const string SessionsWrite = "sessions.write";
        public const string MessagesRead = "messages.read";
        public const string MessagesWrite = "messages.write";
        public const string PaymentsRead = "payments.read";
        public const string PaymentsWrite = "payments.write";

        public static readonly string[] All =
            [SwapsRead, SwapsWrite, SessionsRead, SessionsWrite, MessagesRead, MessagesWrite, PaymentsRead, PaymentsWrite];
    }

    public const string RoleClaim = "role";

    public static IEnumerable<IdentityResource> IdentityResources =>
    [
        new IdentityResources.OpenId(),
        new IdentityResources.Profile()
    ];

    public static IEnumerable<ApiScope> ApiScopes =>
    [
        new(Scopes.SwapsRead, "Read swaps"),
        new(Scopes.SwapsWrite, "Create, change and delete swaps"),
        new(Scopes.SessionsRead, "Read sessions"),
        new(Scopes.SessionsWrite, "Plan, change and complete sessions"),
        new(Scopes.MessagesRead, "Read conversations and messages"),
        new(Scopes.MessagesWrite, "Send and change messages"),
        new(Scopes.PaymentsRead, "Read payments"),
        new(Scopes.PaymentsWrite, "Process and refund payments")
    ];

    /// <summary>
    /// One resource per service; its name is the audience the service validates. The role claim goes into access
    /// tokens because payments permissions also need the admin role.
    /// </summary>
    public static IEnumerable<ApiResource> ApiResources =>
    [
        new("swaps_api", "QPQ Swaps API") { Scopes = { Scopes.SwapsRead, Scopes.SwapsWrite }, UserClaims = { RoleClaim } },
        new("sessions_api", "QPQ Sessions API") { Scopes = { Scopes.SessionsRead, Scopes.SessionsWrite }, UserClaims = { RoleClaim } },
        new("messages_api", "QPQ Messages API") { Scopes = { Scopes.MessagesRead, Scopes.MessagesWrite }, UserClaims = { RoleClaim } },
        new("payments_api", "QPQ Payments API") { Scopes = { Scopes.PaymentsRead, Scopes.PaymentsWrite }, UserClaims = { RoleClaim } }
    ];

    public static IEnumerable<Client> Clients(IConfiguration configuration)
    {
        var userScopes = new[] { IdentityServerConstants.StandardScopes.OpenId, IdentityServerConstants.StandardScopes.Profile }
            .Concat(Scopes.All)
            .ToList();

        var swaggerOrigins = configuration.GetSection("Swagger:RedirectOrigins").Get<string[]>() ?? [];

        return
        [
            // Postman: Authorization Code with a client secret; the callback is Postman's own.
            new Client
            {
                ClientId = "postman",
                ClientName = "Postman",
                ClientSecrets = { new Secret(RequiredSecret(configuration, "Clients:Postman:Secret").Sha256()) },
                AllowedGrantTypes = GrantTypes.Code,
                RequirePkce = false,
                RedirectUris = { "https://oauth.pstmn.io/v1/callback" },
                AllowOfflineAccess = true,
                AllowedScopes = [.. userScopes],
                AccessTokenLifetime = 900
            },

            // Aggregator: Client Credentials, read scopes only; the user goes along in x-user-id.
            new Client
            {
                ClientId = "aggregator_service",
                ClientName = "QPQ Aggregator",
                ClientSecrets = { new Secret(RequiredSecret(configuration, "Clients:Aggregator:Secret").Sha256()) },
                AllowedGrantTypes = GrantTypes.ClientCredentials,
                AllowedScopes = { Scopes.SwapsRead, Scopes.SessionsRead, Scopes.MessagesRead },
                AccessTokenLifetime = 900
            },

            // Swagger UI of each service: public client, Authorization Code with PKCE.
            new Client
            {
                ClientId = "swagger",
                ClientName = "QPQ Swagger UI",
                AllowedGrantTypes = GrantTypes.Code,
                RequirePkce = true,
                RequireClientSecret = false,
                RequireConsent = false,
                RedirectUris = [.. swaggerOrigins.Select(origin => $"{origin}/swagger/oauth2-redirect.html")],
                AllowedCorsOrigins = [.. swaggerOrigins],
                AllowedScopes = [.. userScopes],
                AccessTokenLifetime = 900
            }
        ];
    }

    private static string RequiredSecret(IConfiguration configuration, string key)
        => configuration[key] is { Length: > 0 } secret
            ? secret
            : throw new InvalidOperationException($"{key} is not set. It comes from an AppHost secret parameter.");
}
