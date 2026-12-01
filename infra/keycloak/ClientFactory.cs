using Pulumi;
using Pulumi.Keycloak.OpenId;
using Pulumi.Keycloak.OpenId.Inputs;

namespace Platform.Infrastructure;

/// <summary>
/// Фабрика OpenID-клієнтів (патерн Factory Method): кожен вид клієнта має власний метод, який знає потрібні
/// прапорці grant-ів, тож код стека не повторює однакові налаштування.
/// </summary>
public sealed class ClientFactory(Output<string> realmId)
{
    /// <summary>
    /// Resource server (мікросервіс): confidential-клієнт із увімкненим Authorization Services. Саме в ньому живуть
    /// resources, scopes, політики й дозволи. Отримувати токени для себе йому не потрібно.
    /// </summary>
    public Client CreateResourceServer(string clientId, string description) =>
        new(clientId, new ClientArgs
        {
            RealmId = realmId,
            ClientId = clientId,
            Name = clientId,
            Description = description,
            Enabled = true,
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = false,
            DirectAccessGrantsEnabled = false,
            ServiceAccountsEnabled = true,          // обов'язково для Authorization Services
            Authorization = new ClientAuthorizationArgs
            {
                PolicyEnforcementMode = "ENFORCING",
                // AFFIRMATIVE: достатньо, щоб ХОЧА Б ОДИН дозвіл (будь-якої ролі користувача) спрацював. З UNANIMOUS
                // дозволи інших ролей на той самий ресурс блокували б усіх.
                DecisionStrategy = "AFFIRMATIVE",
                AllowRemoteResourceManagement = true
            }
        });

    /// <summary>Сервіс-до-сервісу (Client Credentials): токен без користувача, наприклад для Aggregator.</summary>
    public Client CreateServiceClient(string clientId, string description) =>
        new(clientId, new ClientArgs
        {
            RealmId = realmId,
            ClientId = clientId,
            Name = clientId,
            Description = description,
            Enabled = true,
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = false,
            DirectAccessGrantsEnabled = false,
            ServiceAccountsEnabled = true
        });

    /// <summary>Публічний клієнт із PKCE (Swagger UI, SPA): секрету немає, Authorization Code + S256.</summary>
    public Client CreatePublicPkceClient(string clientId, string description, string[] redirectUris, string[] webOrigins) =>
        new(clientId, new ClientArgs
        {
            RealmId = realmId,
            ClientId = clientId,
            Name = clientId,
            Description = description,
            Enabled = true,
            AccessType = "PUBLIC",
            StandardFlowEnabled = true,
            PkceCodeChallengeMethod = "S256",
            ValidRedirectUris = redirectUris,
            WebOrigins = webOrigins
        });

    /// <summary>
    /// Клієнт для ручного тестування (Postman): Authorization Code та Direct Access Grants (password), щоб отримати токен
    /// користувача однією командою й обміняти його на RPT.
    /// </summary>
    public Client CreateInteractiveClient(string clientId, string description, string[] redirectUris) =>
        new(clientId, new ClientArgs
        {
            RealmId = realmId,
            ClientId = clientId,
            Name = clientId,
            Description = description,
            Enabled = true,
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = true,
            DirectAccessGrantsEnabled = true,
            ValidRedirectUris = redirectUris,
            WebOrigins = ["+"]
        });

    /// <summary>
    /// Protocol mappers для клієнта, що видає токени користувачів: роль realm потрапляє в access token як claim "role"
    /// (multivalued), а audience — це resource servers, щоб сервіси приймали токен (claim "aud").
    /// </summary>
    public void AddUserTokenMappers(string clientName, Client client, IEnumerable<string> audiences)
    {
        _ = new UserRealmRoleProtocolMapper($"{clientName}-map-role", new UserRealmRoleProtocolMapperArgs
        {
            RealmId = realmId,
            ClientId = client.Id,
            Name = "realm-roles-as-role-claim",
            ClaimName = "role",
            ClaimValueType = "String",
            Multivalued = true,
            AddToAccessToken = true,
            AddToIdToken = true,
            AddToUserinfo = true
        });

        foreach (var audience in audiences)
            _ = new AudienceProtocolMapper($"{clientName}-map-aud-{audience}", new AudienceProtocolMapperArgs
            {
                RealmId = realmId,
                ClientId = client.Id,
                Name = $"audience-{audience}",
                IncludedClientAudience = audience,
                AddToAccessToken = true,
                AddToIdToken = false
            });
    }
}
