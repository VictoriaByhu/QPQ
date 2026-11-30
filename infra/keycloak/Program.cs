using System.Collections.Generic;
using Pulumi;
using Pulumi.Keycloak;
using Pulumi.Keycloak.OpenId;

return await Deployment.RunAsync(() =>
{
    // 1. Realm
    var realm = new Realm("qpq-platform", new RealmArgs
    {
        RealmName = "qpq-platform",
        Enabled = true,
        DisplayName = "QPQ Exchange Platform"
    });

    // 2. Ролі-дозволи (Permissions)
    var readRole = new Role("payments-read", new RoleArgs
    {
        RealmId = realm.Id,
        Name = "payments:read",
        Description = "Read swap deposits and payments"
    });

    var writeRole = new Role("payments-write", new RoleArgs
    {
        RealmId = realm.Id,
        Name = "payments:write",
        Description = "Create swap deposits and payments"
    });

    var refundRole = new Role("payments-refund", new RoleArgs
    {
        RealmId = realm.Id,
        Name = "payments:refund",
        Description = "Refund swap deposits"
    });

    // 3. OIDC Client для тестування (Postman / Swagger)
    var client = new Client("qpq-postman", new ClientArgs
    {
        RealmId = realm.Id,
        ClientId = "qpq-postman",
        Name = "QPQ Postman Client",
        Enabled = true,
        AccessType = "CONFIDENTIAL",
        ClientSecret = "qpq-secret",
        StandardFlowEnabled = true,
        DirectAccessGrantsEnabled = true,
        ValidRedirectUris = { "https://oauth.pstmn.io/v1/callback", "https://localhost:7173/*" },
        WebOrigins = { "+" }
    });

    // 4. Тестові користувачі
    var viewer = new User("viewer-user", new UserArgs
    {
        RealmId = realm.Id,
        Username = "viewer",
        Email = "viewer@qpq.local",
        FirstName = "Swap",
        LastName = "Viewer",
        Enabled = true,
        EmailVerified = true,
        InitialPassword = new Pulumi.Keycloak.Inputs.UserInitialPasswordArgs
        {
            Value = "Pass123!",
            Temporary = false
        }
    });

    var operatorUser = new User("operator-user", new UserArgs
    {
        RealmId = realm.Id,
        Username = "operator",
        Email = "operator@qpq.local",
        FirstName = "Swap",
        LastName = "Operator",
        Enabled = true,
        EmailVerified = true,
        InitialPassword = new Pulumi.Keycloak.Inputs.UserInitialPasswordArgs
        {
            Value = "Pass123!",
            Temporary = false
        }
    });

    var adminUser = new User("admin-user", new UserArgs
    {
        RealmId = realm.Id,
        Username = "admin",
        Email = "admin@qpq.local",
        FirstName = "Platform",
        LastName = "Admin",
        Enabled = true,
        EmailVerified = true,
        InitialPassword = new Pulumi.Keycloak.Inputs.UserInitialPasswordArgs
        {
            Value = "Pass123!",
            Temporary = false
        }
    });

    // 5. Призначення дозволів користувачам
    _ = new UserRoles("viewer-roles", new UserRolesArgs
    {
        RealmId = realm.Id,
        UserId = viewer.Id,
        RoleIds = { readRole.Id }
    });

    _ = new UserRoles("operator-roles", new UserRolesArgs
    {
        RealmId = realm.Id,
        UserId = operatorUser.Id,
        RoleIds = { readRole.Id, writeRole.Id }
    });

    _ = new UserRoles("admin-roles", new UserRolesArgs
    {
        RealmId = realm.Id,
        UserId = adminUser.Id,
        RoleIds = { readRole.Id, writeRole.Id, refundRole.Id }
    });

    return new Dictionary<string, object?>
    {
        ["realm"] = realm.RealmName,
        ["tokenEndpoint"] = Output.Format($"http://localhost:8080/realms/{realm.RealmName}/protocol/openid-connect/token"),
        ["clientId"] = client.ClientId
    };
});