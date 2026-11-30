using Platform.Security.Authorization;
using Pulumi;
using Pulumi.Keycloak;
using Pulumi.Keycloak.OpenId;
using Pulumi.Keycloak.OpenId.Inputs;

namespace Qpq.Keycloak;

/// <summary>An API protected by Keycloak Authorization Services: one resource with the API's scopes.</summary>
public sealed record ResourceServerSpec(string ClientId, string ResourceName, string Uri, string[] Scopes);

public sealed record ResourceServer(ResourceServerSpec Spec, Client Client, Role ReaderRole);

/// <summary>
/// Resource servers swaps-api, sessions-api and payments-api: every scope of the API, one resource, a role policy per
/// realm role and one scope permission per scope whose policies are exactly the roles of the matrix that grant it.
/// messages-api is a plain client: it only gives Keycloak tokens their audience (its endpoints use realm roles).
/// </summary>
public static class ResourceServers
{
    public static readonly ResourceServerSpec[] Specs =
    [
        new("swaps-api", "swaps", "/api/swaps/*", Permissions.Swaps.All),
        new("sessions-api", "sessions", "/api/sessions/*", Permissions.Sessions.All),
        new("payments-api", "payments", "/payments/*", Permissions.Payments.All)
    ];

    public const string AudienceOnlyClientId = "messages-api";

    /// <summary>Composite realm role for service accounts: the "reader" client role of every resource server except payments.</summary>
    public const string ServiceReaderRole = "service-reader";

    public static (IReadOnlyList<ResourceServer> Servers, Client MessagesApi, Role ServiceReader) Create(
        RealmContext ctx, IReadOnlyDictionary<string, Role> realmRoles)
    {
        var servers = Specs.Select(spec => CreateServer(ctx, spec, realmRoles)).ToList();

        var messagesApi = new Client("client-messages-api", new ClientArgs
        {
            RealmId = ctx.Id,
            ClientId = AudienceOnlyClientId,
            Name = "QPQ Messages API",
            Description = "Audience of tokens for messages-api; authorization there is by realm role.",
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = false,
            DirectAccessGrantsEnabled = false
        }, ctx.Options);

        var readers = servers.Where(s => s.Spec.ResourceName != "payments").Select(s => s.ReaderRole.Id).ToList();
        var serviceReader = new Role("role-service-reader", new RoleArgs
        {
            RealmId = ctx.Id,
            Name = ServiceReaderRole,
            Description = "Service accounts that read swaps and sessions (composite of the reader client roles)",
            CompositeRoles = readers
        }, ctx.Options);

        return (servers, messagesApi, serviceReader);
    }

    private static ResourceServer CreateServer(RealmContext ctx, ResourceServerSpec spec, IReadOnlyDictionary<string, Role> realmRoles)
    {
        var client = new Client($"client-{spec.ClientId}", new ClientArgs
        {
            RealmId = ctx.Id,
            ClientId = spec.ClientId,
            Name = $"QPQ {spec.ResourceName} API",
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = false,
            DirectAccessGrantsEnabled = false,
            ServiceAccountsEnabled = true,
            Authorization = new ClientAuthorizationArgs
            {
                PolicyEnforcementMode = "ENFORCING",
                DecisionStrategy = "AFFIRMATIVE",
                AllowRemoteResourceManagement = false,
                KeepDefaults = false
            }
        }, ctx.Options).WithUserIdClaim(ctx);

        var scopes = spec.Scopes.ToDictionary(
            scope => scope,
            scope => new ClientAuthorizationScope($"{spec.ClientId}-scope-{scope.Replace(':', '-')}", new ClientAuthorizationScopeArgs
            {
                RealmId = ctx.Id,
                ResourceServerId = client.ResourceServerId,
                Name = scope,
                DisplayName = scope
            }, ctx.Options));

        var resource = new ClientAuthorizationResource($"{spec.ClientId}-resource", new ClientAuthorizationResourceArgs
        {
            RealmId = ctx.Id,
            ResourceServerId = client.ResourceServerId,
            Name = spec.ResourceName,
            DisplayName = $"QPQ {spec.ResourceName}",
            Type = $"urn:qpq:resources:{spec.ResourceName}",
            Uris = [spec.Uri],
            Scopes = spec.Scopes
        }, ctx.Options.With(scopes.Values));

        // Client-level role for service accounts; granted read access next to the realm roles.
        var readerRole = new Role($"{spec.ClientId}-reader", new RoleArgs
        {
            RealmId = ctx.Id,
            ClientId = client.Id,
            Name = "reader",
            Description = $"Read {spec.ResourceName} (service accounts)"
        }, ctx.Options);

        var rolePolicies = realmRoles.ToDictionary(
            r => r.Key,
            r => RolePolicy(ctx, client, $"{spec.ClientId}-policy-{r.Key}", $"role {r.Key}", r.Value),
            StringComparer.OrdinalIgnoreCase);
        var readerPolicy = RolePolicy(ctx, client, $"{spec.ClientId}-policy-reader", "client role reader", readerRole);

        foreach (var scope in spec.Scopes)
        {
            var policies = PermissionMatrix.Roles
                .Where(row => row.Value.Contains(scope))
                .Select(row => rolePolicies[row.Key].Id)
                .ToList();
            if (scope.EndsWith(":read", StringComparison.Ordinal) && spec.ResourceName != "payments")
                policies.Add(readerPolicy.Id);

            _ = new ClientAuthorizationPermission($"{spec.ClientId}-permission-{scope.Replace(':', '-')}", new ClientAuthorizationPermissionArgs
            {
                RealmId = ctx.Id,
                ResourceServerId = client.ResourceServerId,
                Name = scope,
                Description = $"{scope}: {string.Join(", ", PermissionMatrix.Roles.Where(r => r.Value.Contains(scope)).Select(r => r.Key))}",
                Type = "scope",
                Resources = [resource.Id],
                Scopes = [scopes[scope].Id],
                Policies = policies,
                DecisionStrategy = "AFFIRMATIVE"
            }, ctx.Options);
        }

        return new ResourceServer(spec, client, readerRole);
    }

    private static ClientRolePolicy RolePolicy(RealmContext ctx, Client client, string resourceName, string policyName, Role role)
        => new(resourceName, new ClientRolePolicyArgs
        {
            RealmId = ctx.Id,
            ResourceServerId = client.ResourceServerId,
            Name = policyName,
            Type = "role",
            Logic = "POSITIVE",
            DecisionStrategy = "UNANIMOUS",
            Roles = [new ClientRolePolicyRoleArgs { Id = role.Id, Required = false }]
        }, ctx.Options);
}

internal static class ResourceOptionsExtensions
{
    public static CustomResourceOptions With(this CustomResourceOptions options, IEnumerable<Resource> dependsOn)
        => CustomResourceOptions.Merge(options, new CustomResourceOptions { DependsOn = dependsOn.ToList() });
}
