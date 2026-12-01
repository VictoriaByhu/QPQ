using System.Collections.Immutable;
using Pulumi;
using Pulumi.Keycloak;
using Pulumi.Keycloak.Inputs;
using Pulumi.Keycloak.OpenId;
using Pulumi.Keycloak.OpenId.Inputs;
using Platform.Security;
using Role = Pulumi.Keycloak.Role;

namespace Platform.Infrastructure;

/// <summary>
/// Realm DevRealmDrivers (Лаб. 09, частина 3). Модель авторизації:
///   resource server (клієнт на мікросервіс) → resource + scopes (permissions: "catalog:read", ...)
///   realm role (admin / manager / user / guest) → role policy → scope permission (role policy + scopes ресурсу).
/// Користувач отримує RPT через UMA ticket grant; сервіс читає з нього claim authorization.permissions (без запитів до Keycloak).
/// </summary>
public sealed class KeycloakStack : Stack
{
    private const string RealmName = "DevRealmDrivers";

    [Output] public Output<string> Realm { get; set; }
    [Output] public Output<string> Issuer { get; set; }
    [Output] public Output<string> TokenEndpoint { get; set; }
    [Output] public Output<ImmutableDictionary<string, string>> ResourceServers { get; set; }
    [Output] public Output<string> PostmanClientSecret { get; set; }
    [Output] public Output<string> AggregatorClientSecret { get; set; }
    [Output] public Output<ImmutableArray<string>> TestUsers { get; set; }

    public KeycloakStack()
    {
        var config = new Pulumi.Config();
        var baseUrl = new Pulumi.Config("keycloak").Get("url") ?? "http://localhost:8080";
        var testPassword = config.Get("testUserPassword") ?? "Passw0rd!";

        var realm = new Realm("realm", new RealmArgs
        {
            RealmName = RealmName,
            DisplayName = "QPQ Dev Realm",
            Enabled = true,
            SslRequired = "none",                 // лише локальна розробка по http
            AccessTokenLifespan = "15m"
        });

        // ── Realm roles ───────────────────────────────────────────────────────────────────────────
        var roles = RolePermissionMatrix.ByRole.Keys
            .ToDictionary(name => name, name => new Role($"role-{name}", new RoleArgs
            {
                RealmId = realm.Id,
                Name = name,
                Description = $"QPQ role: {name}"
            }));

        var factory = new ClientFactory(realm.Id);

        // ── Resource servers: scopes + resource + role policies + scope permissions ───────────────
        var servers = new Dictionary<string, Client>();
        foreach (var (resourceName, permissions) in Permissions.ByResource)
        {
            var server = factory.CreateResourceServer(resourceName, $"QPQ resource server: {resourceName}");
            servers[resourceName] = server;

            var scopes = permissions.ToDictionary(p => p, p => new ClientAuthorizationScope($"{resourceName}-scope-{p.Replace(':', '-')}",
                new ClientAuthorizationScopeArgs
                {
                    RealmId = realm.Id,
                    ResourceServerId = server.Id,
                    Name = p
                }));

            var resource = new ClientAuthorizationResource($"{resourceName}-resource", new ClientAuthorizationResourceArgs
            {
                RealmId = realm.Id,
                ResourceServerId = server.Id,
                Name = resourceName,
                DisplayName = resourceName,
                Uris = [$"/{resourceName}/*"],
                Scopes = permissions
            }, new CustomResourceOptions { DependsOn = [.. scopes.Values] });

            foreach (var (roleName, role) in roles)
            {
                var allowed = RolePermissionMatrix.For(roleName).Intersect(permissions).ToArray();
                if (allowed.Length == 0) continue;     // у ролі немає жодного права на цей ресурс — політику не створюємо

                var policy = new ClientRolePolicy($"{resourceName}-policy-{roleName}", new ClientRolePolicyArgs
                {
                    RealmId = realm.Id,
                    ResourceServerId = server.Id,
                    Name = $"role-{roleName}",
                    DecisionStrategy = "UNANIMOUS",
                    Logic = "POSITIVE",
                    Type = "role",
                    Roles = new[] { new Pulumi.Keycloak.OpenId.Inputs.ClientRolePolicyRoleArgs { Id = role.Id, Required = true } }
                });

                _ = new ClientAuthorizationPermission($"{resourceName}-perm-{roleName}", new ClientAuthorizationPermissionArgs
                {
                    RealmId = realm.Id,
                    ResourceServerId = server.Id,
                    Name = $"{roleName}-{resourceName}",
                    DecisionStrategy = "UNANIMOUS",
                    Type = "scope",
                    Policies = [policy.Id],
                    Resources = [resource.Id],
                    Scopes = allowed.Select(a => scopes[a].Id).ToArray()
                });
            }
        }

        // ── Клієнти для людей і сервісів (фабрика) ───────────────────────────────────────────────
        var swaggerOrigins = new[] { 5000, 5241, 5242, 5243, 5244, 5245 }.Select(p => $"http://localhost:{p}").ToArray();
        var swagger = factory.CreatePublicPkceClient("swagger", "Swagger UI (Authorization Code + PKCE)",
            swaggerOrigins.Select(o => $"{o}/swagger/oauth2-redirect.html").ToArray(), swaggerOrigins);
        var postman = factory.CreateInteractiveClient("postman", "Postman / ручне тестування",
            ["https://oauth.pstmn.io/v1/callback", "https://oauth.pstmn.io/v1/browser-callback"]);
        var aggregator = factory.CreateServiceClient("aggregator_service", "Aggregator (Client Credentials)");

        // Protocol mappers: claim "role" (ролі realm) та audience = resource servers у токенах користувачів.
        var audiences = Permissions.ByResource.Keys.ToArray();
        factory.AddUserTokenMappers("swagger", swagger, audiences);
        factory.AddUserTokenMappers("postman", postman, audiences);

        // ── Тестові користувачі: по одному на роль ───────────────────────────────────────────────
        var users = new List<string>();
        foreach (var (roleName, role) in roles)
        {
            var username = $"{roleName}.user";
            var user = new User($"user-{roleName}", new UserArgs
            {
                RealmId = realm.Id,
                Username = username,
                Email = $"{username}@qpq.local",
                EmailVerified = true,
                FirstName = char.ToUpperInvariant(roleName[0]) + roleName[1..],
                LastName = "Tester",
                Enabled = true,
                InitialPassword = new UserInitialPasswordArgs { Value = testPassword, Temporary = false }
            });

            _ = new UserRoles($"user-roles-{roleName}", new UserRolesArgs
            {
                RealmId = realm.Id,
                UserId = user.Id,
                RoleIds = [role.Id],
                Exhaustive = true
            });
            users.Add(username);
        }

        Realm = realm.RealmName;
        Issuer = Output.Format($"{baseUrl}/realms/{realm.RealmName}");
        TokenEndpoint = Output.Format($"{baseUrl}/realms/{realm.RealmName}/protocol/openid-connect/token");
        ResourceServers = Output.All(servers.Select(s => s.Value.ClientId.Apply(id => (s.Key, id))))
            .Apply(pairs => pairs.ToImmutableDictionary(p => p.Item1, p => p.id));
        PostmanClientSecret = Output.CreateSecret(postman.ClientSecret);
        AggregatorClientSecret = Output.CreateSecret(aggregator.ClientSecret);
        TestUsers = Output.Create(users.ToImmutableArray());
    }
}
