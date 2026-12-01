using Platform.Security;
using System.Reflection;
using Catalog.Api.Caching;
using Platform.Caching;
using Platform.EventBus;
using Catalog.Api.Grpc;
using Catalog.Api.HealthChecks;
using Catalog.Api.Middleware;
using Catalog.Bll.Caching;
using Catalog.Bll.Mapping;
using Catalog.Api.Metrics;
using Catalog.Bll.Services;
using Catalog.Bll.Validators;
using Catalog.Dal;
using Catalog.Dal.Interfaces;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Platform.ServiceDefaults.Correlation;
using Platform.ServiceDefaults.Grpc;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Рядок підключення: appsettings.json (LocalDB) -> User Secrets (Development) ->
// Aspire (ресурс CatalogDb) -> змінна оточення ConnectionStrings__CatalogDb.
var connectionString = builder.Configuration.GetConnectionString("CatalogDb")
    ?? throw new InvalidOperationException("Connection string 'CatalogDb' is missing");

// Логування (Serilog), трасування (OpenTelemetry), health checks і service discovery — зі спільного ServiceDefaults.
// SQL-команди EF Core вмикаються в appsettings.Development.json (Serilog:MinimumLevel:Override).
builder.AddServiceDefaults();

// Лаб. 09: автентифікація (JwtBearer за Auth:Mode) і авторизація за permissions; рішення про доступ приймає сам сервіс.
builder.AddPlatformSecurity(Permissions.Catalog.Resource);

// gRPC-сервер (Лаб. 06): AddGrpc + LoggingInterceptor і окремий HTTP/2-endpoint, порт якого дає AppHost (GRPC_PORT).
builder.AddGrpcServerDefaults();

// Health checks (Лаб. 07): база — Unhealthy (без неї сервіс не працює), теги "ready" збирає /health/ready;
// gRPC Health Checking Protocol віддає той самий стан для Aggregator (порт gRPC), короткий таймаут — швидке виявлення збою.
builder.Services.AddCatalogHealthChecks(connectionString);      // SQL Server + gRPC Health (HealthChecks/)

// Брокер повідомлень (Лаб. 08): publisher подій SkillChanged. Рядок підключення "messaging" передає Aspire;
// без нього (тести, запуск без AppHost) події лише логуються й сервіс працює як раніше.
builder.AddEventPublisher();                                   // IConnection (Aspire.RabbitMQ.Client) + RabbitMqEventPublisher

// DAL: DbContext і Unit of Work (один контекст на HTTP-запит).
builder.Services.AddDbContext<CatalogDbContext>(o => o.UseSqlServer(connectionString));
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// Кешування (Лаб. 06): L1 IMemoryCache + L2 Redis зі спільної бібліотеки Platform.Caching (ресурс "redis" в AppHost).
builder.AddTwoLevelCache("Catalog");

// BLL: сервіси, AutoMapper і валідатори FluentValidation (викликаються явно в контролерах).
// Кожен сервіс обгорнутий декоратором з кешем: контролери й gRPC залежать від інтерфейсу й не знають про кеш.
builder.Services.AddScoped<SkillService>();
// Лаб. 07: метрики стоять зовні кешу — гістограма тривалості показує те, що бачить клієнт (з попаданнями в кеш).
builder.Services.AddSingleton<CatalogMetrics>();
builder.Services.AddScoped<ISkillService>(sp =>
    new MeteredSkillService(
        new CachedSkillService(sp.GetRequiredService<SkillService>(), sp.GetRequiredService<ITwoLevelCache>()),
        sp.GetRequiredService<CatalogMetrics>()));
builder.Services.AddScoped<CategoryService>();
builder.Services.AddScoped<ICategoryService>(sp =>
    new CachedCategoryService(sp.GetRequiredService<CategoryService>(), sp.GetRequiredService<ITwoLevelCache>()));
builder.Services.AddScoped<TagService>();
builder.Services.AddScoped<ITagService>(sp =>
    new CachedTagService(sp.GetRequiredService<TagService>(), sp.GetRequiredService<ITwoLevelCache>()));

builder.Services.AddHostedService<CacheWarmupService>();

builder.Services.AddAutoMapper(cfg =>
{
    var licenseKey = builder.Configuration["AutoMapper:LicenseKey"];
    if (!string.IsNullOrWhiteSpace(licenseKey))
        cfg.LicenseKey = licenseKey;
    cfg.AddProfile<CatalogProfile>();
});

builder.Services.AddValidatorsFromAssemblyContaining<CreateSkillDtoValidator>();

builder.Services.AddControllers();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
    ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "QPQ Catalog API",
        Version = "v1",
        Description = "Skills subdomain: skills reference book, categories, levels and tags (EF Core, Lab 03)."
    });
    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, xmlFile));
});

var app = builder.Build();

// Міграції та сідінг під час старту. Сідінг вимикається в Production або через Database:Seed=false.
if (app.Configuration.GetValue("Database:Migrate", true))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

    if (db.Database.IsRelational()) await db.Database.MigrateAsync();
    else await db.Database.EnsureCreatedAsync();                      // тести на InMemory

    if (!app.Environment.IsProduction() && app.Configuration.GetValue("Database:Seed", true))
        await DbInitializer.SeedAsync(db);
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<RequestContextMiddleware>();
app.UseSerilogRequestLogging(o =>
    o.EnrichDiagnosticContext = (diag, http) => diag.Set("RequestPath", http.Request.Path.Value));
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UsePlatformSecurity();
app.MapControllers();
app.MapGrpcService<CatalogGrpcService>();
app.MapGrpcHealthChecksService();               // grpc.health.v1.Health/Check — стан сервісу для Aggregator       // gRPC (HTTP/2) для Aggregator; REST лишається для зовнішніх клієнтів
app.MapDefaultEndpoints();
app.MapCacheHealth();                           // GET /health/cache: hits/misses/hitRatio за рівнями

app.Run();

// Потрібно інтеграційним тестам (WebApplicationFactory<Program>).
public partial class Program;
