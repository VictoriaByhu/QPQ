using System.Reflection;
using Auth.Api.Data;
using Auth.Api.Middleware;
using Auth.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Platform.Security;
using Platform.ServiceDefaults.Correlation;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Рядок підключення: Aspire (ресурс IdentityDb) -> ConnectionStrings__IdentityDb; без AppHost — User Secrets або appsettings (LocalDB).
var connectionString = builder.Configuration.GetConnectionString("IdentityDb")
    ?? throw new InvalidOperationException("Connection string 'IdentityDb' is missing");

builder.AddServiceDefaults();

// Auth Service видає й сам перевіряє власні JWT: режим береться з Auth:Mode (у appsettings за замовчуванням Jwt).
builder.AddPlatformSecurity();

// Налаштування JWT: issuer, audience і секретний ключ однакові для всіх сервісів (AppHost передає Jwt__SecretKey).
builder.Services.AddOptions<JwtSettings>().Bind(builder.Configuration.GetSection(JwtSettings.SectionName))
    .Validate(s => s.SecretKey.Length >= 32, "Jwt:SecretKey must be at least 32 characters.")
    .ValidateOnStart();

// База Identity окрема від бізнес-мікросервісів.
builder.Services.AddDbContext<ApplicationDbContext>(o => o.UseSqlServer(connectionString));

// AddIdentityCore (без cookie-автентифікації, яку додає AddIdentity): API працює лише з JWT.
builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Lockout.AllowedForNewUsers = true;

        options.User.RequireUniqueEmail = true;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// Токени підтвердження email і скидання пароля: одноразові (змінюється security stamp) і з обмеженим строком дії.
builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(2));

builder.Services.AddSingleton<IJwtTokenService, JwtTokenService>();
builder.Services.AddSingleton<MockEmailService>();
builder.Services.AddSingleton<IEmailService>(sp => sp.GetRequiredService<MockEmailService>());
builder.Services.AddScoped<AuthService>();

builder.Services.AddHealthChecks().AddSqlServer(connectionString, name: "sqlserver", tags: ["ready", "db"]);

builder.Services.AddControllers();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
    ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<AuthExceptionHandler>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "QPQ Auth API", Version = "v1", Description = "ASP.NET Identity + JWT (Lab 09, part 1)." });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
        Description = "Access token з /auth/login."
    });
    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml"));
});

var app = builder.Build();

// Міграції та початкові дані: ролі User/Admin завжди, демонстраційні користувачі — лише поза Production.
if (app.Configuration.GetValue("Database:Migrate", true))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

    if (db.Database.IsRelational()) await db.Database.MigrateAsync();
    else await db.Database.EnsureCreatedAsync();                      // тести на InMemory

    await DbSeeder.SeedAsync(scope.ServiceProvider, app.Configuration,
        seedDemoUsers: !app.Environment.IsProduction() && app.Configuration.GetValue("Database:Seed", true));
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UsePlatformSecurity();
app.MapControllers();
app.MapDefaultEndpoints();

app.Run();

// Потрібно інтеграційним тестам (WebApplicationFactory<Program>).
public partial class Program;
