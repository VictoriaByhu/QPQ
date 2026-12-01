using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

var builder = DistributedApplication.CreateBuilder(args);

// ── Автентифікація (Лаб. 09): режим вибирається конфігурацією Auth:Mode ─────────────────────────
// Jwt            — власний Auth Service (ASP.NET Identity + JWT), база IdentityDb (за замовчуванням);
// IdentityServer — Duende IdentityServer (OAuth 2.0 / OIDC), база IdentityServerDb;
// Keycloak       — Keycloak (realm DevRealmDrivers), яке наповнює Pulumi-проєкт;
// None           — без захисту (для порівняння з попередніми лабораторними).
// Змінити режим: dotnet user-secrets set "Auth:Mode" "Keycloak" --project Platform.AppHost (або змінна оточення Auth__Mode).
var authMode = builder.Configuration["Auth:Mode"] ?? "Jwt";
bool IsMode(string name) => string.Equals(authMode, name, StringComparison.OrdinalIgnoreCase);

// Секретний ключ підпису JWT (режим Jwt): Aspire генерує його сам, зберігає в User Secrets і передає всім сервісам,
// щоб кожен мікросервіс міг перевіряти підпис незалежно, без звернення до Auth Service.
var jwtSecret = builder.AddParameter("jwt-secret",
    new GenerateParameterDefault { MinLength = 48, Special = false }, secret: true, persist: true);

// ── Бази даних ───────────────────────────────────────────────────────────────────────────────
// За замовчуванням усе працює локально: SQL Server і MongoDB піднімаються в контейнерах (WithDataVolume —
// дані зберігаються між перезапусками), нічого налаштовувати не потрібно, окрім пароля SQL Server.
// Щоб перемкнути КОНКРЕТНУ базу на віддалений сервер, задайте її рядок підключення в User Secrets AppHost:
//   dotnet user-secrets set "ConnectionStrings:UserSkillsDb" "<рядок підключення>" --project Platform.AppHost
//   (так само CatalogDb і MatchingDb). Без секрету використовується локальний контейнер.
bool IsExternal(string name) => !string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(name));

var localSqlNeeded = !IsExternal("UserSkillsDb") || !IsExternal("CatalogDb")
    || !IsExternal("IdentityDb") || (IsMode("IdentityServer") && !IsExternal("IdentityServerDb"));
IResourceBuilder<SqlServerServerResource>? sql = null;
if (localSqlNeeded)
{
    // Пароль SQL Server Aspire генерує сам під час першого запуску й зберігає в User Secrets AppHost на цій машині
    // (Parameters:sql-password) — клонувати й запускати можна без жодних налаштувань. Власний пароль можна задати там само.
    var sqlPassword = builder.AddParameter("sql-password",
        new GenerateParameterDefault { MinLength = 20, Special = false }, secret: true, persist: true);
    sql = builder.AddSqlServer("sql", sqlPassword).WithDataVolume();
}

// Ім'я ресурсу = ім'я рядка підключення в сервісі (ConnectionStrings:<ім'я>), друге значення — ім'я бази на сервері.
IResourceBuilder<IResourceWithConnectionString> userSkillsDb;                 // Лаб. 02: ADO.NET + Dapper
if (IsExternal("UserSkillsDb"))
{
    userSkillsDb = builder.AddConnectionString("UserSkillsDb");               // віддалений сервер: схема вже розгорнута (db/p1)
}
else
{
    var local = sql!.AddDatabase("UserSkillsDb", "QPQ_UserSkills");
    userSkillsDb = local;

    // UserSkills працює з T-SQL-схемою та збереженими процедурами (db/p1) — застосовуємо їх, щойно база створена.
    var scriptsDir = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "db", "p1"));
    builder.Eventing.Subscribe<ResourceReadyEvent>(local.Resource, async (e, ct) =>
    {
        var logger = e.Services.GetRequiredService<ResourceLoggerService>().GetLogger(local.Resource);
        var connectionString = await local.Resource.ConnectionStringExpression.GetValueAsync(ct)
            ?? throw new InvalidOperationException("UserSkillsDb connection string is not available");

        await SqlScriptRunner.RunAsync(connectionString,
            new[] { "userskills.schema.sql", "userskills.procedures.sql", "userskills.seed.sql" }
                .Select(f => Path.Combine(scriptsDir, f)), logger, ct);
    });
}

IResourceBuilder<IResourceWithConnectionString> catalogDb = IsExternal("CatalogDb")   // Лаб. 03: EF Core
    ? builder.AddConnectionString("CatalogDb")                                         // міграції застосує сам Catalog.Api
    : sql!.AddDatabase("CatalogDb", "QPQ_CatalogEf");

IResourceBuilder<IResourceWithConnectionString> matchingDb = IsExternal("MatchingDb") // Лаб. 04: MongoDB
    ? builder.AddConnectionString("MatchingDb")
    : builder.AddMongoDB("mongo").WithDataVolume().AddDatabase("MatchingDb", "QPQ_Matching");

// ── Бази безпеки (Лаб. 09): окремі від бізнес-мікросервісів, кожна — лише у своєму режимі ───────────
// Auth Service (режим Jwt): IdentityDb. IdentityServer (режим IdentityServer): IdentityServerDb. Перемикання на віддалений
// сервер — так само через User Secrets (ConnectionStrings:IdentityDb / ConnectionStrings:IdentityServerDb).
IResourceBuilder<IResourceWithConnectionString>? identityDb = null;
IResourceBuilder<IResourceWithConnectionString>? identityServerDb = null;
identityDb = IsExternal("IdentityDb")                                                  // ресурс IdentityDb — завжди; Auth.Api посилається на нього в режимі Jwt
    ? builder.AddConnectionString("IdentityDb")                                        // міграції застосує сам Auth.Api
    : sql!.AddDatabase("IdentityDb", "QPQ_Identity");

if (IsMode("IdentityServer"))
    identityServerDb = IsExternal("IdentityServerDb")
        ? builder.AddConnectionString("IdentityServerDb")                              // міграції застосує сам IdentityServer
        : sql!.AddDatabase("IdentityServerDb", "QPQ_IdentityServer");

// ── Redis (Лаб. 06): розподілений кеш, спільний для всіх екземплярів сервісів ─────────────────
// Окремий контейнер; WithDataVolume зберігає кеш між перезапусками. Рядок підключення Aspire передає
// сервісам як ConnectionStrings:redis — в appsettings адресу Redis прописувати не потрібно.
var redis = builder.AddRedis("redis").WithDataVolume();

// ── RabbitMQ (Лаб. 08): брокер повідомлень для асинхронних подій між сервісами ───────────────
// WithDataVolume — черги й persistent-повідомлення переживають перезапуск; WithManagementPlugin — веб-інтерфейс
// керування (порт 15672: exchanges, черги, bindings, DLQ). Облікові дані генерує Aspire, а рядок підключення
// передається сервісам як ConnectionStrings:messaging (builder.AddRabbitMQClient("messaging")).
// Catalog публікує події, UserSkills і Matching їх споживають.
var rabbit = builder.AddRabbitMQ("messaging")
    .WithDataVolume()
    .WithManagementPlugin(port: 15672);

// Спільні налаштування безпеки (Лаб. 09): режим, секрет JWT (режим Jwt) і Authority (IdentityServer / Keycloak).
IResourceBuilder<T> WithAuth<T>(IResourceBuilder<T> resource) where T : IResourceWithEnvironment
{
    resource.WithEnvironment("Auth__Mode", authMode);
    if (IsMode("Jwt")) resource.WithEnvironment("Jwt__SecretKey", jwtSecret);
    return resource;
}

// ── Мікросервіси з Лаб. 02–04: WithReference(БД) — порти й рядки підключення призначає Aspire ──
// Лаб. 06: кожен сервіс має ще й окремий gRPC-endpoint "grpc" (лише HTTP/2). Без TLS HTTP/2 не узгоджується
// через ALPN, тому REST (HTTP/1.1) і gRPC (h2c) слухають різні порти; порт gRPC сервіс бере зі змінної GRPC_PORT.
var userSkills = builder.AddProject<Projects.UserSkills_Api>("userskills-api")
    .WithReference(userSkillsDb).WaitFor(userSkillsDb)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbit).WaitFor(rabbit)                                // споживає SkillChanged (копія довідника Skills)
    .WithHttpEndpoint(name: "grpc", env: "GRPC_PORT")
    .WithHttpHealthCheck("/health");
WithAuth(userSkills);

var catalog = builder.AddProject<Projects.Catalog_Api>("catalog-api")
    .WithReference(catalogDb).WaitFor(catalogDb)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbit).WaitFor(rabbit)                                // публікує SkillChanged
    .WithHttpEndpoint(name: "grpc", env: "GRPC_PORT")
    .WithHttpHealthCheck("/health");
WithAuth(catalog);

var matching = builder.AddProject<Projects.Matching_WebApi>("matching-api")
    .WithReference(matchingDb).WaitFor(matchingDb)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbit).WaitFor(rabbit)                                // споживає SkillChanged (skillName у документах)
    .WithEnvironment("Database__Seed", IsExternal("MatchingDb") ? "false" : "true")   // демо-дані лише для локальної бази
    .WithHttpEndpoint(name: "grpc", env: "GRPC_PORT")
    .WithHttpHealthCheck("/health");
WithAuth(matching);

// ── Payments (Лаб. 09): заглушка ресурсу з матриці прав payments:read / process / refund ──────────
var payments = builder.AddProject<Projects.Payments_Api>("payments-api")
    .WithHttpHealthCheck("/health");
WithAuth(payments);

// ── Auth Service (Лаб. 09, режим Jwt): ASP.NET Identity + JWT, окрема база IdentityDb ────────────
IResourceBuilder<ProjectResource>? auth = null;
if (IsMode("Jwt"))
{
    auth = builder.AddProject<Projects.Auth_Api>("auth-api")
        .WithReference(identityDb!).WaitFor(identityDb!)
        .WithHttpHealthCheck("/health");
    WithAuth(auth);
}

// ── Duende IdentityServer (Лаб. 09, режим IdentityServer): OAuth 2.0 / OIDC, окрема база IdentityServerDb ──
// Порт 5100 фіксований: він збігається з Authority за замовчуванням у Platform.Security та з issuer у токенах.
IResourceBuilder<ProjectResource>? identityServer = null;
if (IsMode("IdentityServer"))
{
    identityServer = builder.AddProject<Projects.Platform_IdentityServer>("identityserver")
        .WithReference(identityServerDb!).WaitFor(identityServerDb!)
        .WithHttpEndpoint(port: 5100, name: "http", isProxied: false)
        .WithEnvironment("ASPNETCORE_URLS", "http://localhost:5100")
        .WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
        .WithExternalHttpEndpoints()
        .WithHttpHealthCheck("/health");
}

// ── Aggregator → Gateway: порядок запуску БД/Redis → сервіси → Aggregator → Gateway задається ланцюжками WaitFor ──
// Правило: кожне WithReference (передає адресу/рядок підключення) має пару WaitFor (чекає на health check ресурсу).
//   БД, Redis ─► userskills-api, catalog-api, matching-api ─► aggregator ─► gateway (порт 5000)
// Aggregator викликає сервіси через gRPC (endpoint "grpc"), кешує зібрані відповіді в Redis; для зовнішніх клієнтів лишається HTTP.
var aggregator = builder.AddProject<Projects.Platform_Aggregator>("aggregator")
    .WithHttpEndpoint()                                                   // порт призначає Aspire; знаходиться за іменем "aggregator"
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithReference(userSkills).WaitFor(userSkills)
    .WithReference(catalog).WaitFor(catalog)
    .WithReference(matching).WaitFor(matching)
    .WithReference(redis).WaitFor(redis)
    .WithHttpHealthCheck("/health");
WithAuth(aggregator);

// ── Keycloak (Лаб. 09, частина 3, траєкторія A): realm DevRealmDrivers створює Pulumi-проєкт infra/keycloak ──
// Контейнер лише піднімає сервер; realm, ресурси, ролі, політики, клієнти й користувачі описані кодом (IaC):
//   cd infra/keycloak && pulumi up
// Порт 8080 фіксований: він збігається з Authority за замовчуванням у Platform.Security (http://localhost:8080/realms/DevRealmDrivers).
IResourceBuilder<KeycloakResource>? keycloak = null;
if (IsMode("Keycloak"))
{
    var keycloakAdminPassword = builder.AddParameter("keycloak-admin-password",
        new GenerateParameterDefault { MinLength = 20, Special = false }, secret: true, persist: true);
    keycloak = builder.AddKeycloak("keycloak", port: 8080, adminPassword: keycloakAdminPassword)
        .WithDataVolume("qpq-keycloak-data");
}

// Мікросервіси чекають на провайдера токенів, бо під час старту завантажують його метадані (JWKS).
foreach (var service in new IResourceBuilder<ProjectResource>[] { userSkills, catalog, matching, payments, aggregator })
{
    if (identityServer is not null) service.WaitFor(identityServer);
    if (keycloak is not null) service.WaitFor(keycloak);
}

var gateway = builder.AddProject<Projects.Platform_ApiGateway>("gateway")
    // єдина точка входу для клієнтів; у режимі публікації (aspirate/Kubernetes) контейнер слухає 8080, а Service — 5000
    .WithHttpEndpoint(port: 5000, targetPort: builder.ExecutionContext.IsPublishMode ? 8080 : null, name: "public")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithExternalHttpEndpoints()
    .WithReference(userSkills).WaitFor(userSkills)
    .WithReference(catalog).WaitFor(catalog)
    .WithReference(matching).WaitFor(matching)
    .WithReference(aggregator).WaitFor(aggregator)
    .WithReference(payments).WaitFor(payments)
    .WithHttpHealthCheck("/health", endpointName: "public");
WithAuth(gateway);
if (auth is not null) gateway.WithReference(auth).WaitFor(auth);          // маршрути /auth/** і /users/**

builder.Build().Run();
