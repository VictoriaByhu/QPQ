var builder = DistributedApplication.CreateBuilder(args);

var swapsScript = string.Join(
    Environment.NewLine,
    new[] { "schema.sql", "procedures.sql", "seed.sql" }
        .Select(file => File.ReadAllText(Path.Combine(builder.AppHostDirectory, "..", "db", "p1", file)).TrimEnd())
        .Select(sql => sql.EndsWith("GO", StringComparison.OrdinalIgnoreCase) ? sql : sql + Environment.NewLine + "GO"));

var sqlPassword = builder.AddParameter("sql-password", secret: true);
var sql = builder.AddSqlServer("sql", sqlPassword).WithDataVolume();
var swapsDb = sql.AddDatabase("SwapsDb", "QPQ_Swaps").WithCreationScript(swapsScript);
var sessionsDb = sql.AddDatabase("SessionsDb", "QPQ_SessionsEf");
var identityDb = sql.AddDatabase("IdentityDb", "QPQ_Identity");

var mongo = builder.AddMongoDB("mongo").WithDataVolume();
var messagesDb = mongo.AddDatabase("MessagesDb", "QPQ_Messages");

var redis = builder.AddRedis("redis").WithDataVolume();

// Swap events: swaps-api publishes, sessions-api and messages-api keep their copies in sync.
var rabbit = builder.AddRabbitMQ("messaging")
    .WithDataVolume()
    .WithManagementPlugin();

// Auth Service (ASP.NET Identity + JWT). Its HMAC key is shared with everything that validates its tokens;
// the seed password is the one of the test users alice.admin, mark.manager, ulya.user and gina.guest.
var jwtSigningKey = builder.AddParameter("jwt-signing-key", secret: true);
var authSeedPassword = builder.AddParameter("auth-seed-password", secret: true);

var auth = builder.AddProject<Projects.Auth_Api>("auth-api")
    .WithReference(identityDb).WaitFor(identityDb)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithEnvironment("Seed__Password", authSeedPassword)
    .WithEnvironment("Email__PublicBaseUrl", "https://localhost:7265")
    .WithHttpHealthCheck("/health");

// Duende IdentityServer: its own SQL Server with its own password, the IdentityServerDb database and fixed port 5005
// (5000 belongs to the gateway). Client secrets of postman and aggregator_service are secret parameters.
var identityServerSqlPassword = builder.AddParameter("identityserver-sql-password", secret: true);
var identityServerSql = builder.AddSqlServer("identityserver-sql", identityServerSqlPassword).WithDataVolume();
var identityServerDb = identityServerSql.AddDatabase("IdentityServerDb", "QPQ_IdentityServer");
var postmanClientSecret = builder.AddParameter("identityserver-postman-secret", secret: true);
var aggregatorClientSecret = builder.AddParameter("identityserver-aggregator-secret", secret: true);

var identityServer = builder.AddProject<Projects.Platform_IdentityServer>("identityserver", launchProfileName: "https")
    .WithReference(identityServerDb).WaitFor(identityServerDb)
    .WithEnvironment("Clients__Postman__Secret", postmanClientSecret)
    .WithEnvironment("Clients__Aggregator__Secret", aggregatorClientSecret)
    .WithEnvironment("Seed__Password", authSeedPassword)
    .WithHttpHealthCheck("/health");

// Kubernetes (publish mode) has no TLS between pods: IdentityServer is reached and issues tokens over plain HTTP there.
var isPublish = builder.ExecutionContext.IsPublishMode;
var identityServerUrl = identityServer.GetEndpoint(isPublish ? "http" : "https");
if (isPublish)
    identityServer.WithEnvironment("IdentityServer__IssuerUri", identityServerUrl);

// Keycloak (realm QpqRealm, provisioned by infra/keycloak with Pulumi). Admin password is a secret parameter;
// the data volume keeps the realm between runs.
var keycloakAdminPassword = builder.AddParameter("keycloak-admin-password", secret: true);
var keycloak = builder.AddKeycloak("keycloak", 8080, adminPassword: keycloakAdminPassword)
    .WithDataVolume();

// Published, Keycloak would run "start" (production), which needs a hostname and TLS; the cluster demo runs it in dev mode.
if (isPublish)
    keycloak.WithArgs(context =>
    {
        context.Args.Clear();
        context.Args.Add("start-dev");
    });

// WithHttpHealthCheck makes the dashboard show real health and makes WaitFor wait for Healthy, not just a started process.
// /health answers 200 for Healthy and Degraded, so a stopped Redis does not hold back the services that depend on it.
// Every service validates Auth Service tokens, so each one gets the shared HMAC key.
var swaps = builder.AddProject<Projects.Swaps_Api>("swaps-api")
    .WithReference(swapsDb).WaitFor(swapsDb)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbit).WaitFor(rabbit)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithReference(identityServer).WaitFor(identityServer)
    .WithEnvironment("IdentityServer__Authority", identityServerUrl)
    .WithReference(keycloak).WaitFor(keycloak)
    .WithHttpHealthCheck("/health");

var sessions = builder.AddProject<Projects.Sessions_Api>("sessions-api")
    .WithReference(sessionsDb).WaitFor(sessionsDb)
    .WithReference(rabbit).WaitFor(rabbit)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithReference(identityServer).WaitFor(identityServer)
    .WithEnvironment("IdentityServer__Authority", identityServerUrl)
    .WithReference(keycloak).WaitFor(keycloak)
    .WithHttpHealthCheck("/health");

var messages = builder.AddProject<Projects.Messages_WebApi>("messages-api")
    .WithReference(messagesDb).WaitFor(messagesDb)
    .WithReference(rabbit).WaitFor(rabbit)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithReference(identityServer).WaitFor(identityServer)
    .WithEnvironment("IdentityServer__Authority", identityServerUrl)
    .WithReference(keycloak).WaitFor(keycloak)
    .WithHttpHealthCheck("/health");

// In Kubernetes gRPC runs as h2c on a separate HTTP/2-only port 8081; port 8080 keeps HTTP/1.1 + HTTP/2 for REST
// and probes. Locally nothing changes: gRPC goes over the https endpoints.
if (isPublish)
{
    foreach (var grpcService in new[] { swaps, sessions, messages })
        grpcService.WithHttpEndpoint(targetPort: 8081, name: "grpc")
            .WithEnvironment("Kestrel__Endpoints__http__Url", "http://+:8080")
            .WithEnvironment("Kestrel__Endpoints__grpc__Url", "http://+:8081")
            .WithEnvironment("Kestrel__Endpoints__grpc__Protocols", "Http2");
}

// Demo payments service with stubs; admin only.
var payments = builder.AddProject<Projects.Payments_Api>("payments-api")
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithReference(identityServer).WaitFor(identityServer)
    .WithEnvironment("IdentityServer__Authority", identityServerUrl)
    .WithReference(keycloak).WaitFor(keycloak)
    .WithHttpHealthCheck("/health");

var aggregator = builder.AddProject<Projects.Platform_Aggregator>("aggregator")
    .WithReference(swaps).WithReference(sessions).WithReference(messages)
    .WithReference(redis).WaitFor(redis)
    .WaitFor(swaps).WaitFor(sessions).WaitFor(messages)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithReference(identityServer).WaitFor(identityServer)
    .WithEnvironment("IdentityServer__Authority", identityServerUrl)
    .WithReference(keycloak).WaitFor(keycloak)
    .WithEnvironment("IdentityServer__ClientSecret", aggregatorClientSecret)
    .WithHttpHealthCheck("/health");

// Logical names of the services' "grpc" endpoints; service discovery resolves them to http://<service>:8081.
if (isPublish)
    aggregator
        .WithEnvironment("Grpc__Swaps", "http://_grpc.swaps-api")
        .WithEnvironment("Grpc__Sessions", "http://_grpc.sessions-api")
        .WithEnvironment("Grpc__Messages", "http://_grpc.messages-api");

builder.AddProject<Projects.Platform_ApiGateway>("gateway")
    .WithHttpEndpoint(port: 5000, name: "public")
    .WithReference(swaps).WithReference(sessions).WithReference(messages)
    .WithReference(aggregator)
    .WithReference(auth).WithReference(payments)
    .WaitFor(aggregator).WaitFor(auth).WaitFor(payments)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithEnvironment("IdentityServer__Authority", identityServerUrl)
    .WithReference(keycloak).WaitFor(keycloak)
    .WithHttpHealthCheck("/health");

builder.Build().Run();
