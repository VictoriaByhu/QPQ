using Pulumi;
using Pulumi.Keycloak;
using Qpq.Keycloak;

// Keycloak realm QpqRealm as code. Admin credentials and the test users' password come from the stack config:
//   pulumi config set --secret adminPassword <keycloak admin password>
//   pulumi config set --secret demoUserPassword <temporary password of the test users>
return await Deployment.RunAsync(() =>
{
    var config = new Pulumi.Config();
    var keycloakUrl = config.Get("keycloakUrl") ?? "http://localhost:8080";

    var provider = new Provider("keycloak", new ProviderArgs
    {
        Url = keycloakUrl,
        Realm = "master",
        ClientId = "admin-cli",
        Username = config.Get("adminUsername") ?? "admin",
        Password = config.RequireSecret("adminPassword")
    });
    var options = new CustomResourceOptions { Provider = provider };

    var realm = QpqRealm.Create(keycloakUrl, options);
    var roles = RealmRoles.Create(realm);
    var (servers, messagesApi, serviceReader) = ResourceServers.Create(realm, roles);

    var apis = servers.ToDictionary(s => s.Spec.ClientId, s => s.Client);
    apis[ResourceServers.AudienceOnlyClientId] = messagesApi;
    var clients = Clients.Create(realm, apis, serviceReader);

    var users = Users.Create(realm, roles, config.RequireSecret("demoUserPassword"));

    var allClients = new Dictionary<string, Pulumi.Keycloak.OpenId.Client>(apis)
    {
        ["qpq.postman"] = clients.Postman,
        ["qpq.swagger"] = clients.Swagger,
        ["qpq.aggregator"] = clients.Aggregator
    };

    return new Dictionary<string, object?>
    {
        ["RealmUrl"] = $"{keycloakUrl}/realms/{QpqRealm.Name}",
        ["AdminConsoleUrl"] = $"{keycloakUrl}/admin/master/console/#/{QpqRealm.Name}",
        ["ClientIds"] = allClients.Keys.Order().ToList(),
        ["ClientSecrets"] = Output.CreateSecret(Output.All(
                clients.Postman.ClientSecret, clients.Aggregator.ClientSecret,
                apis["swaps-api"].ClientSecret, apis["sessions-api"].ClientSecret, apis["payments-api"].ClientSecret)
            .Apply(s => new Dictionary<string, string>
            {
                ["qpq.postman"] = s[0],
                ["qpq.aggregator"] = s[1],
                ["swaps-api"] = s[2],
                ["sessions-api"] = s[3],
                ["payments-api"] = s[4]
            })),
        ["Users"] = users.Select(u => u.Username).ToList()
    };
});
