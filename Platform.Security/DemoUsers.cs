using Platform.Security.Authorization;

namespace Platform.Security;

/// <summary>A test user of one role. Its id is the GUID that the seed data of Swaps, Sessions and Messages uses.</summary>
public sealed record DemoUser(Guid Id, string UserName, string Email, string FirstName, string LastName, string Role)
{
    public string DisplayName => $"{FirstName} {LastName}";
}

/// <summary>
/// Test users seeded by Auth Service, IdentityServer and Keycloak alike, one per role, so the existing demo data
/// (swaps, sessions, conversations) belongs to them. Passwords are never here: they come from secrets.
/// </summary>
public static class DemoUsers
{
    public static readonly DemoUser Alice = new(
        Guid.Parse("3f2a9c10-6b1e-4d7a-9a51-0c8e5d2b7f01"), "alice.admin", "alice.admin@qpq.local", "Alice", "Admin", PermissionMatrix.Admin);

    public static readonly DemoUser Mark = new(
        Guid.Parse("7c4d1e22-8a3f-4b6c-b0e9-5f1a2d3c4e02"), "mark.manager", "mark.manager@qpq.local", "Mark", "Manager", PermissionMatrix.Manager);

    public static readonly DemoUser Ulya = new(
        Guid.Parse("b19e6a33-2c5d-47f8-8d14-9a0b3e6f5c03"), "ulya.user", "ulya.user@qpq.local", "Ulya", "User", PermissionMatrix.User);

    public static readonly DemoUser Gina = new(
        Guid.Parse("e8d05b44-9f7a-4c21-a6b3-1d2e4f7a8b04"), "gina.guest", "gina.guest@qpq.local", "Gina", "Guest", PermissionMatrix.Guest);

    public static readonly IReadOnlyList<DemoUser> All = [Alice, Mark, Ulya, Gina];
}
