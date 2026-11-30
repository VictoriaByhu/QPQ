using Platform.Security;
using Pulumi;
using Pulumi.Keycloak;
using Pulumi.Keycloak.Inputs;

namespace Qpq.Keycloak;

/// <summary>
/// One test user per role (alice.admin, mark.manager, ulya.user, gina.guest). The <c>user_id</c> attribute carries the
/// GUID of the seed data, since a Keycloak user's own id (<c>sub</c>) cannot be chosen. The password is temporary.
/// </summary>
public static class Users
{
    public static IReadOnlyList<User> Create(RealmContext ctx, IReadOnlyDictionary<string, Role> realmRoles, Output<string> password)
        => DemoUsers.All.Select(demo =>
        {
            var user = new User($"user-{demo.UserName}", new UserArgs
            {
                RealmId = ctx.Id,
                Username = demo.UserName,
                Email = demo.Email,
                EmailVerified = true,
                FirstName = demo.FirstName,
                LastName = demo.LastName,
                Enabled = true,
                Attributes = { [QpqRealm.UserIdAttribute] = demo.Id.ToString("D") },
                InitialPassword = new UserInitialPasswordArgs { Value = password, Temporary = true }
            }, ctx.Options);

            _ = new UserRoles($"user-{demo.UserName}-roles", new UserRolesArgs
            {
                RealmId = ctx.Id,
                UserId = user.Id,
                RoleIds = [realmRoles[demo.Role].Id],
                Exhaustive = false
            }, ctx.Options);

            return user;
        }).ToList();
}
