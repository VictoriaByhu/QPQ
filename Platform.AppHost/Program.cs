var builder = DistributedApplication.CreateBuilder(args);

var sqlPassword = builder.AddParameter("sql-password", secret: true);

// 1. Бази даних, Кеш та Брокер повідомлень з постійним сховищем
var sql = builder.AddSqlServer("sql", sqlPassword)
                 .WithDataVolume("sql-data");

var identityDb = sql.AddDatabase("IdentityDb");

var mongo = builder.AddMongoDB("mongo")
                   .WithDataVolume("ReviewsDb")
                   .AddDatabase("ReviewsDb");

var redis = builder.AddRedis("redis")
                   .WithDataVolume("redis-data");

var rabbit = builder.AddRabbitMQ("messaging")
                    .WithDataVolume("rabbitmq-data")
                    .WithManagementPlugin();

// 2. Сервіси (з перевіркою стану /health)
var authApi = builder.AddProject<Projects.Auth_Api>("auth-api")
                     .WithReference(identityDb)
                     .WaitFor(identityDb)
                     .WithHttpHealthCheck("/health");

var reviewsApi = builder.AddProject<Projects.QPQ_Reviews_WebApi>("reviews-api")
                        .WithReference(mongo)
                        .WaitFor(mongo)
                        .WithReference(redis)
                        .WaitFor(redis)
                        .WithReference(rabbit)
                        .WaitFor(rabbit)
                        .WithHttpHealthCheck("/health");

// 3. Агрегатор (чекає на Healthy стан reviews-api та Redis)
var aggregator = builder.AddProject<Projects.Platform_Aggregator>("aggregator")
                        .WithReference(reviewsApi)
                        .WaitFor(reviewsApi)
                        .WithReference(redis)
                        .WaitFor(redis)
                        .WithHttpHealthCheck("/health");

// 4. API Gateway
var gateway = builder.AddProject<Projects.Platform_ApiGateway>("gateway")
                     .WithReference(authApi)
                     .WaitFor(authApi)
                     .WithReference(reviewsApi)
                     .WithReference(aggregator)
                     .WaitFor(aggregator)
                     .WithHttpHealthCheck("/health");
var identityServerSql = builder.AddSqlServer("identityserver-sql", sqlPassword)
                               .WithDataVolume("identityserver-sql-data");
var identityServerDb = identityServerSql.AddDatabase("IdentityServerDb");

var identityServer = builder.AddProject<Projects.Platform_IdentityServer>("identityserver")
                            .WithReference(identityServerDb)
                            .WaitFor(identityServerDb)
                            .WithHttpEndpoint(port: 5000, name: "ids-http")
                            .WithHttpHealthCheck("/health");
var keycloak = builder.AddContainer("keycloak", "quay.io/keycloak/keycloak", "26.0")
                      .WithArgs("start-dev")
                      .WithEnvironment("KEYCLOAK_ADMIN", "admin")
                      .WithEnvironment("KEYCLOAK_ADMIN_PASSWORD", "admin")
                      .WithHttpEndpoint(port: 8080, targetPort: 8080, name: "http");

var paymentsApi = builder.AddProject<Projects.Payments_Api>("payments-api")
                         .WaitFor(keycloak)
                         .WithHttpHealthCheck("/health");

builder.Build().Run();