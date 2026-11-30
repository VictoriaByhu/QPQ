using Pulumi;
using Pulumi.Keycloak;
using Pulumi.Keycloak.Inputs;
using Pulumi.Keycloak.OpenId;

namespace Qpq.Keycloak;

/// <summary>The realm, its user profile (with the <c>user_id</c> attribute) and the client scope that puts it into tokens.</summary>
public sealed record RealmContext(Realm Realm, ClientScope UserIdScope, CustomResourceOptions Options, string KeycloakUrl)
{
    public Output<string> Id => Realm.Id;
}

public static class QpqRealm
{
    public const string Name = "QpqRealm";

    /// <summary>User attribute and claim with the platform user id (the GUID of the seed data).</summary>
    public const string UserIdAttribute = "user_id";

    public const string UserIdScopeName = "qpq-user";

    public static RealmContext Create(string keycloakUrl, CustomResourceOptions options)
    {
        var realm = new Realm("qpq-realm", new RealmArgs
        {
            RealmName = Name,
            Enabled = true,
            DisplayName = "QPQ",
            RegistrationAllowed = true,
            ResetPasswordAllowed = true,
            RememberMe = true,
            VerifyEmail = false,
            LoginWithEmailAllowed = true,
            LoginTheme = "keycloak",
            AccountTheme = "keycloak.v3",
            AdminTheme = "keycloak.v2",
            EmailTheme = "keycloak",
            SslRequired = "external",
            PasswordPolicy = "length(8) and digits(1) and upperCase(1) and specialChars(1)",
            AccessTokenLifespan = "15m"
        }, options);

        // Keycloak 24+ keeps only declared user attributes; user_id is declared here, visible and editable by admins only.
        _ = new RealmUserProfile("qpq-user-profile", new RealmUserProfileArgs
        {
            RealmId = realm.Id,
            UnmanagedAttributePolicy = "ADMIN_VIEW",
            Attributes =
            {
                Attribute("username", "${username}", userEditable: false),
                Attribute("email", "${email}", userEditable: true),
                Attribute("firstName", "${firstName}", userEditable: true),
                Attribute("lastName", "${lastName}", userEditable: true),
                Attribute(UserIdAttribute, "Platform user id", userEditable: false, adminOnly: true)
            }
        }, options);

        var userIdScope = new ClientScope("qpq-user-scope", new ClientScopeArgs
        {
            RealmId = realm.Id,
            Name = UserIdScopeName,
            Description = "Platform user id (user_id) in access and id tokens",
            IncludeInTokenScope = false
        }, options);

        _ = new UserAttributeProtocolMapper("qpq-user-id-mapper", new UserAttributeProtocolMapperArgs
        {
            RealmId = realm.Id,
            ClientScopeId = userIdScope.Id,
            Name = UserIdAttribute,
            UserAttribute = UserIdAttribute,
            ClaimName = UserIdAttribute,
            ClaimValueType = "String",
            AddToAccessToken = true,
            AddToIdToken = true,
            AddToUserinfo = true
        }, options);

        return new RealmContext(realm, userIdScope, options, keycloakUrl);
    }

    private static RealmUserProfileAttributeArgs Attribute(string name, string displayName, bool userEditable, bool adminOnly = false)
        => new()
        {
            Name = name,
            DisplayName = displayName,
            Permissions = new RealmUserProfileAttributePermissionsArgs
            {
                Views = adminOnly ? ["admin"] : ["admin", "user"],
                Edits = userEditable ? ["admin", "user"] : ["admin"]
            }
        };
}
