using Pulumi;
using Pulumi.Keycloak;
using Pulumi.Keycloak.Inputs;
using Pulumi.Keycloak.OpenId;

namespace Qpq.Keycloak;

/// <summary>The realm with its user profile; the <c>user_id</c> claim is added per client (see <see cref="ClientFactory.WithUserIdClaim"/>).</summary>
public sealed record RealmContext(Realm Realm, CustomResourceOptions Options, string KeycloakUrl)
{
    public Output<string> Id => Realm.Id;
}

public static class QpqRealm
{
    public const string Name = "QpqRealm";

    /// <summary>User attribute and claim with the platform user id (the GUID of the seed data).</summary>
    public const string UserIdAttribute = "user_id";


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

        return new RealmContext(realm, options, keycloakUrl);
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
