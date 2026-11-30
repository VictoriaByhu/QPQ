using Pulumi;
using Pulumi.Keycloak.OpenId;

namespace Qpq.Keycloak;

/// <summary>Client factory: the flow-specific settings, default scopes and audience mappers live here once.</summary>
public static class ClientFactory
{
    /// <summary>Scopes every user-facing client gets by default.</summary>
    public static readonly string[] UserDefaultScopes = ["acr", "basic", "profile", "email", "roles", "web-origins"];

    public static readonly string[] ServiceDefaultScopes = ["acr", "basic", "roles"];

    /// <summary>Authorization Code client; public with PKCE (S256) or confidential with a generated secret.</summary>
    public static Client AuthorizationCodeClient(this RealmContext ctx, string clientId, string name,
        string[] redirectUris, string[] webOrigins, bool publicClient, bool directAccessGrants = false)
        => new($"client-{clientId}", new ClientArgs
        {
            RealmId = ctx.Id,
            ClientId = clientId,
            Name = name,
            AccessType = publicClient ? "PUBLIC" : "CONFIDENTIAL",
            StandardFlowEnabled = true,
            ImplicitFlowEnabled = false,
            DirectAccessGrantsEnabled = directAccessGrants,
            ServiceAccountsEnabled = false,
            PkceCodeChallengeMethod = publicClient ? "S256" : "",
            ValidRedirectUris = redirectUris,
            ValidPostLogoutRedirectUris = ["+"],
            WebOrigins = webOrigins,
            FullScopeAllowed = true
        }, ctx.Options);

    /// <summary>Client Credentials client: a confidential client with a service account and no user flows.</summary>
    public static Client ClientCredentialsClient(this RealmContext ctx, string clientId, string name)
        => new($"client-{clientId}", new ClientArgs
        {
            RealmId = ctx.Id,
            ClientId = clientId,
            Name = name,
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = false,
            DirectAccessGrantsEnabled = false,
            ServiceAccountsEnabled = true
        }, ctx.Options);

    public static Client WithDefaultScopes(this Client client, RealmContext ctx, params string[] scopes)
    {
        _ = new ClientDefaultScopes($"{client.GetResourceName()}-default-scopes", new ClientDefaultScopesArgs
        {
            RealmId = ctx.Id,
            ClientId = client.Id,
            DefaultScopes = scopes
        }, ctx.Options);
        return client;
    }

    /// <summary>
    /// Adds the <c>user_id</c> claim (the seed GUID from the user attribute) to the client's tokens. Keycloak builds an
    /// RPT with the mappers of the resource server client (its audience), so resource servers get this mapper as well.
    /// </summary>
    public static Client WithUserIdClaim(this Client client, RealmContext ctx)
    {
        _ = new UserAttributeProtocolMapper($"{client.GetResourceName()}-user-id", new UserAttributeProtocolMapperArgs
        {
            RealmId = ctx.Id,
            ClientId = client.Id,
            Name = QpqRealm.UserIdAttribute,
            UserAttribute = QpqRealm.UserIdAttribute,
            ClaimName = QpqRealm.UserIdAttribute,
            ClaimValueType = "String",
            AddToAccessToken = true,
            AddToIdToken = true,
            AddToUserinfo = true
        }, ctx.Options);
        return client;
    }

    /// <summary>Puts the given API clients into the token's <c>aud</c>, so the APIs accept the token (and an RPT can be asked for).</summary>
    public static Client WithAudiences(this Client client, RealmContext ctx, IReadOnlyDictionary<string, Client> apis)
    {
        foreach (var (apiClientId, api) in apis)
            _ = new AudienceProtocolMapper($"{client.GetResourceName()}-aud-{apiClientId}", new AudienceProtocolMapperArgs
            {
                RealmId = ctx.Id,
                ClientId = client.Id,
                Name = $"audience {apiClientId}",
                IncludedClientAudience = apiClientId,
                AddToAccessToken = true,
                AddToIdToken = false
            }, CustomResourceOptions.Merge(ctx.Options, new CustomResourceOptions { DependsOn = { api } }));
        return client;
    }

    public static Client WithServiceAccountRealmRole(this Client client, RealmContext ctx, Pulumi.Keycloak.Role role)
    {
        _ = new ClientServiceAccountRealmRole($"{client.GetResourceName()}-sa-{role.GetResourceName()}", new ClientServiceAccountRealmRoleArgs
        {
            RealmId = ctx.Id,
            ServiceAccountUserId = client.ServiceAccountUserId,
            Role = role.Name
        }, ctx.Options);
        return client;
    }
}

public sealed record QpqClients(Client Postman, Client Swagger, Client Aggregator);

/// <summary>qpq.postman and qpq.swagger (Authorization Code), qpq.aggregator (Client Credentials).</summary>
public static class Clients
{
    private static readonly string[] SwaggerOrigins =
        ["https://localhost:7180", "https://localhost:7190", "https://localhost:7200", "https://localhost:7220"];

    public static QpqClients Create(RealmContext ctx, IReadOnlyDictionary<string, Client> apis, Pulumi.Keycloak.Role serviceReader)
    {
        var postman = ctx.AuthorizationCodeClient("qpq.postman", "Postman",
                redirectUris: ["https://oauth.pstmn.io/v1/callback"],
                webOrigins: [],
                publicClient: false,
                directAccessGrants: true)
            .WithDefaultScopes(ctx, ClientFactory.UserDefaultScopes)
            .WithUserIdClaim(ctx)
            .WithAudiences(ctx, apis);

        var swagger = ctx.AuthorizationCodeClient("qpq.swagger", "QPQ Swagger UI",
                redirectUris: [.. SwaggerOrigins.Select(origin => $"{origin}/swagger/oauth2-redirect.html")],
                webOrigins: SwaggerOrigins,
                publicClient: true)
            .WithDefaultScopes(ctx, ClientFactory.UserDefaultScopes)
            .WithUserIdClaim(ctx)
            .WithAudiences(ctx, apis);

        var aggregator = ctx.ClientCredentialsClient("qpq.aggregator", "QPQ Aggregator")
            .WithDefaultScopes(ctx, ClientFactory.ServiceDefaultScopes)
            .WithAudiences(ctx, apis.Where(a => a.Key != "payments-api").ToDictionary())
            .WithServiceAccountRealmRole(ctx, serviceReader);

        return new QpqClients(postman, swagger, aggregator);
    }
}
