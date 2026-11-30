using Duende.IdentityServer;
using Duende.IdentityServer.Models;

namespace Platform.IdentityServer;

public static class Config
{
    public static IEnumerable<IdentityResource> IdentityResources =>
        [
            new IdentityResources.OpenId(),
            new IdentityResources.Profile()
        ];

    public static IEnumerable<ApiScope> ApiScopes =>
        [
            new ApiScope("orders_api", "Orders API"),
            new ApiScope("products_api", "Products API"),
            new ApiScope("reviews_api", "Reviews API"),
            new ApiScope("orders.read", "Read orders"),
            new ApiScope("orders.write", "Write orders"),
            new ApiScope("reviews.read", "Read reviews"),
            new ApiScope("reviews.write", "Write reviews")
        ];

    public static IEnumerable<ApiResource> ApiResources =>
        [
            new ApiResource("orders_api", "Orders Service")
            {
                Scopes = { "orders_api", "orders.read", "orders.write" }
            },
            new ApiResource("products_api", "Products Service")
            {
                Scopes = { "products_api" }
            },
            new ApiResource("reviews_api", "Reviews Service")
            {
                Scopes = { "reviews_api", "reviews.read", "reviews.write" }
            }
        ];

    public static IEnumerable<Client> Clients =>
        [
            // 1. Postman Ч Authorization Code Flow
            new Client
            {
                ClientId = "postman",
                ClientName = "Postman Client",
                AllowedGrantTypes = GrantTypes.Code,
                ClientSecrets = { new Secret("secret".Sha256()) },
                RedirectUris = { "https://oauth.pstmn.io/v1/callback" },
                AllowedScopes =
                {
                    IdentityServerConstants.StandardScopes.OpenId,
                    IdentityServerConstants.StandardScopes.Profile,
                    "orders_api", "products_api", "reviews_api",
                    "orders.read", "orders.write", "reviews.read", "reviews.write"
                },
                AllowOfflineAccess = true
            },

            // 2. Aggregator Ч Client Credentials Flow (service-to-service)
            new Client
            {
                ClientId = "aggregator_service",
                ClientName = "Platform Aggregator",
                AllowedGrantTypes = GrantTypes.ClientCredentials,
                ClientSecrets = { new Secret("aggregator_secret".Sha256()) },
                AllowedScopes = { "orders_api", "products_api", "reviews_api", "orders.read", "reviews.read" }
            },

            // 3. Swagger UI Ч Public Client з PKCE (без секрету)
            new Client
            {
                ClientId = "swagger",
                ClientName = "Swagger UI",
                AllowedGrantTypes = GrantTypes.Code,
                RequirePkce = true,
                RequireClientSecret = false,
                RedirectUris =
                {
                    "https://localhost:5001/swagger/oauth2-redirect.html",
                    "https://localhost:7192/swagger/oauth2-redirect.html"
                },
                AllowedCorsOrigins =
                {
                    "https://localhost:5001",
                    "https://localhost:7192"
                },
                AllowedScopes =
                {
                    IdentityServerConstants.StandardScopes.OpenId,
                    IdentityServerConstants.StandardScopes.Profile,
                    "orders_api", "reviews_api", "orders.read", "reviews.read"
                }
            }
        ];
}