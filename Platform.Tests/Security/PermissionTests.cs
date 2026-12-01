using System.Security.Claims;
using System.Text.Json;
using Platform.Security;

namespace Platform.Tests.Security;

/// <summary>Лаб. 09: матриця ролей і спосіб, яким permissions дістаються з токена (без звернення до Identity Provider).</summary>
public class PermissionTests
{
    private static ClaimsPrincipal Principal(params Claim[] claims) =>
        new(new ClaimsIdentity(claims, "test", "unique_name", "role"));

    [Theory]
    [InlineData("admin", Permissions.Catalog.Delete, true)]
    [InlineData("admin", Permissions.Payments.Refund, true)]
    [InlineData("manager", Permissions.Catalog.Update, true)]
    [InlineData("manager", Permissions.Catalog.Delete, false)]      // менеджер: PUT — 200, DELETE — 403
    [InlineData("manager", Permissions.Payments.Process, false)]
    [InlineData("user", Permissions.Catalog.Read, true)]
    [InlineData("user", Permissions.Catalog.Update, false)]
    [InlineData("user", Permissions.Payments.Read, false)]          // user на payments — 403
    [InlineData("guest", Permissions.Catalog.Read, true)]
    [InlineData("guest", Permissions.UserSkills.Create, false)]
    [InlineData("unknown-role", Permissions.Catalog.Read, false)]
    public void Matrix_allows_exactly_what_the_table_says(string role, string permission, bool expected) =>
        Assert.Equal(expected, RolePermissionMatrix.Allows(role, permission));

    [Fact]
    public void Matrix_roles_are_case_insensitive_so_Identity_roles_map_to_it() =>
        Assert.True(RolePermissionMatrix.Allows("Admin", Permissions.Catalog.Delete));

    [Fact]
    public void Admin_has_every_permission_in_the_catalog() =>
        Assert.True(Permissions.All.All(p => RolePermissionMatrix.Allows(RolePermissionMatrix.Admin, p)));

    [Fact]
    public void Jwt_mode_unions_permissions_of_all_roles()
    {
        var user = Principal(new Claim("role", "User"), new Claim("role", "guest"));

        var permissions = PermissionResolver.Resolve(user, AuthMode.Jwt);

        Assert.Contains(Permissions.UserSkills.Create, permissions);
        Assert.DoesNotContain(Permissions.Catalog.Delete, permissions);
    }

    [Fact]
    public void IdentityServer_read_scope_gives_only_read()
    {
        var user = Principal(new Claim("scope", "catalog.read"));

        var permissions = PermissionResolver.Resolve(user, AuthMode.IdentityServer);

        Assert.Equal([Permissions.Catalog.Read], permissions);
    }

    [Fact]
    public void IdentityServer_write_scope_gives_everything_except_read()
    {
        var permissions = PermissionResolver.FromScope("catalog.write").ToList();

        Assert.Contains(Permissions.Catalog.Delete, permissions);
        Assert.DoesNotContain(Permissions.Catalog.Read, permissions);
        Assert.DoesNotContain(Permissions.UserSkills.Create, permissions);   // чужий ресурс
    }

    [Fact]
    public void IdentityServer_scopes_may_arrive_as_one_space_separated_claim()
    {
        var user = Principal(new Claim("scope", "catalog.read matches.read"));

        var permissions = PermissionResolver.Resolve(user, AuthMode.IdentityServer);

        Assert.Contains(Permissions.Matching.Read, permissions);
        Assert.Contains(Permissions.Catalog.Read, permissions);
    }

    [Fact]
    public void Keycloak_mode_reads_authorization_permissions_claim()
    {
        var rpt = JsonSerializer.Serialize(new
        {
            permissions = new[]
            {
                new { rsname = "catalog-api", scopes = new[] { Permissions.Catalog.Read, Permissions.Catalog.Update } }
            }
        });

        var permissions = PermissionResolver.Resolve(Principal(new Claim("authorization", rpt)), AuthMode.Keycloak);

        Assert.Equal(2, permissions.Count);
        Assert.Contains(Permissions.Catalog.Update, permissions);
        Assert.DoesNotContain(Permissions.Catalog.Delete, permissions);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"permissions\":42}")]
    public void Keycloak_mode_ignores_malformed_authorization_claim(string value)
    {
        var permissions = PermissionResolver.Resolve(Principal(new Claim("authorization", value)), AuthMode.Keycloak);

        Assert.Empty(permissions);
    }

    [Fact]
    public void Keycloak_mode_does_not_trust_role_claims()
    {
        var permissions = PermissionResolver.Resolve(Principal(new Claim("role", "admin")), AuthMode.Keycloak);

        Assert.Empty(permissions);
    }
}
