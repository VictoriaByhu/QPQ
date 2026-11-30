using Duende.IdentityServer.EntityFramework.DbContexts;
using Duende.IdentityServer.EntityFramework.Mappers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Platform.IdentityServer.Data;
using Platform.IdentityServer.Models;

namespace Platform.IdentityServer;

public static class SeedData
{
    public static async Task EnsureSeedDataAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();

        var persistedGrantDb = scope.ServiceProvider.GetRequiredService<PersistedGrantDbContext>();
        await persistedGrantDb.Database.MigrateAsync();

        var configDb = scope.ServiceProvider.GetRequiredService<ConfigurationDbContext>();
        await configDb.Database.MigrateAsync();

        var appDb = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await appDb.Database.MigrateAsync();

        if (!await configDb.Clients.AnyAsync())
        {
            foreach (var client in Config.Clients)
                configDb.Clients.Add(client.ToEntity());
            await configDb.SaveChangesAsync();
        }

        if (!await configDb.IdentityResources.AnyAsync())
        {
            foreach (var resource in Config.IdentityResources)
                configDb.IdentityResources.Add(resource.ToEntity());
            await configDb.SaveChangesAsync();
        }

        if (!await configDb.ApiScopes.AnyAsync())
        {
            foreach (var apiScope in Config.ApiScopes)
                configDb.ApiScopes.Add(apiScope.ToEntity());
            await configDb.SaveChangesAsync();
        }

        if (!await configDb.ApiResources.AnyAsync())
        {
            foreach (var apiResource in Config.ApiResources)
                configDb.ApiResources.Add(apiResource.ToEntity());
            await configDb.SaveChangesAsync();
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (await userManager.FindByNameAsync("alice") is null)
        {
            var alice = new ApplicationUser
            {
                UserName = "alice",
                Email = "alice@qpq.local",
                FullName = "Alice Smith",
                EmailConfirmed = true
            };
            await userManager.CreateAsync(alice, "Pass123$");
        }
    }
}