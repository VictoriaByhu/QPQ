using System.Globalization;
using Auth.Api.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Security;

namespace Auth.Api.Data;

public static class AppRoles
{
    public const string Admin = "Admin";
    public const string Manager = "Manager";
    public const string User = "User";
    public const string Guest = "Guest";

    public static readonly string[] All = [Admin, Manager, User, Guest];

    /// <summary>Auth Service role name for a matrix role ("admin" → "Admin").</summary>
    public static string FromMatrix(string role) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(role);
}

/// <summary>Applies migrations, creates the roles and seeds the test users with the GUIDs of the demo data.</summary>
public sealed class IdentitySeeder(
    ApplicationDbContext db,
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole> roles,
    IOptions<SeedOptions> seedOptions,
    ILogger<IdentitySeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        await db.Database.MigrateAsync(ct);

        foreach (var role in AppRoles.All)
            if (!await roles.RoleExistsAsync(role))
                EnsureSucceeded(await roles.CreateAsync(new IdentityRole(role)), $"role {role}");

        var options = seedOptions.Value;
        if (string.IsNullOrWhiteSpace(options.Password))
        {
            logger.LogWarning("Seed:Password is not set; test users are not seeded");
            return;
        }

        foreach (var demo in DemoUsers.All)
        {
            var id = demo.Id.ToString("D");
            if (await users.FindByIdAsync(id) is not null)
                continue;

            var email = demo == DemoUsers.Alice ? options.AdminEmail : demo.Email;
            var user = new ApplicationUser
            {
                Id = id,
                UserName = demo.UserName,
                Email = email,
                EmailConfirmed = true,
                DisplayName = demo.DisplayName
            };

            EnsureSucceeded(await users.CreateAsync(user, options.Password), $"user {demo.UserName}");
            EnsureSucceeded(await users.AddToRoleAsync(user, AppRoles.FromMatrix(demo.Role)), $"role of {demo.UserName}");
            logger.LogInformation("Seeded user {UserName} ({UserId}) with role {Role}", demo.UserName, id, demo.Role);
        }
    }

    private static void EnsureSucceeded(IdentityResult result, string what)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(
                $"Seeding {what} failed: {string.Join("; ", result.Errors.Select(e => e.Description))}");
    }
}
