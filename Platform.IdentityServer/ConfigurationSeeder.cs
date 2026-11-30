using System.Globalization;
using Duende.IdentityServer.EntityFramework.DbContexts;
using Duende.IdentityServer.EntityFramework.Mappers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Platform.IdentityServer.Data;
using Platform.Security;

namespace Platform.IdentityServer;

/// <summary>
/// Applies the migrations of the three contexts, writes <see cref="Config"/> into the configuration store
/// (replacing what was there, so a changed secret or redirect takes effect) and seeds roles and test users
/// with the GUIDs of the demo data.
/// </summary>
public sealed class ConfigurationSeeder(
    ConfigurationDbContext configuration,
    PersistedGrantDbContext grants,
    ApplicationDbContext identity,
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole> roles,
    IConfiguration appConfiguration,
    ILogger<ConfigurationSeeder> logger)
{
    private static readonly string[] Roles = ["Admin", "Manager", "User", "Guest"];

    public async Task SeedAsync(CancellationToken ct = default)
    {
        await grants.Database.MigrateAsync(ct);
        await configuration.Database.MigrateAsync(ct);
        await identity.Database.MigrateAsync(ct);

        await SeedConfigurationAsync(ct);
        await SeedUsersAsync();
    }

    private async Task SeedConfigurationAsync(CancellationToken ct)
    {
        configuration.Clients.RemoveRange(await configuration.Clients.ToListAsync(ct));
        configuration.IdentityResources.RemoveRange(await configuration.IdentityResources.ToListAsync(ct));
        configuration.ApiScopes.RemoveRange(await configuration.ApiScopes.ToListAsync(ct));
        configuration.ApiResources.RemoveRange(await configuration.ApiResources.ToListAsync(ct));
        await configuration.SaveChangesAsync(ct);

        configuration.IdentityResources.AddRange(Config.IdentityResources.Select(r => r.ToEntity()));
        configuration.ApiScopes.AddRange(Config.ApiScopes.Select(s => s.ToEntity()));
        configuration.ApiResources.AddRange(Config.ApiResources.Select(r => r.ToEntity()));
        configuration.Clients.AddRange(Config.Clients(appConfiguration).Select(c => c.ToEntity()));
        await configuration.SaveChangesAsync(ct);

        logger.LogInformation("IdentityServer configuration seeded from Config.cs");
    }

    private async Task SeedUsersAsync()
    {
        foreach (var role in Roles)
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole(role));

        var password = appConfiguration["Seed:Password"];
        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Seed:Password is not set; test users are not seeded");
            return;
        }

        foreach (var demo in DemoUsers.All)
        {
            var id = demo.Id.ToString("D");
            if (await users.FindByIdAsync(id) is not null)
                continue;

            var user = new ApplicationUser
            {
                Id = id,
                UserName = demo.UserName,
                Email = demo.Email,
                EmailConfirmed = true,
                DisplayName = demo.DisplayName
            };

            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
                throw new InvalidOperationException(
                    $"Seeding {demo.UserName} failed: {string.Join("; ", created.Errors.Select(e => e.Description))}");

            await users.AddToRoleAsync(user, CultureInfo.InvariantCulture.TextInfo.ToTitleCase(demo.Role));
            logger.LogInformation("Seeded user {UserName} ({UserId}) with role {Role}", demo.UserName, id, demo.Role);
        }
    }
}
