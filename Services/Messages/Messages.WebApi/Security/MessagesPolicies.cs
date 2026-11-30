namespace Messages.WebApi.Security;

/// <summary>
/// IdentityServer scope policies of messages-api. Each one requires the matching permission, so it is met by the
/// scope itself (IdentityServer), by a role of an Auth Service token, or by a Keycloak realm role.
/// </summary>
public static class MessagesPolicies
{
    public const string Read = "messages.read";
    public const string Write = "messages.write";
}
