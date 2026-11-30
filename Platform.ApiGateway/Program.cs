using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// JWT Authentication у Gateway
var jwtSettings = builder.Configuration.GetSection("JwtSettings");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidAudience = jwtSettings["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings["SecretKey"]!)),
            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("authenticated", policy => policy.RequireAuthenticatedUser());
});

// Включаємо Service Discovery Aspire для YARP
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();

var app = builder.Build();

app.MapDefaultEndpoints();

// === Middleware для CorrelationId та Логування маршрутизації ===
app.Use(async (context, next) =>
{
    var correlationId = context.Request.Headers["X-Correlation-Id"].FirstOrDefault() ?? Guid.NewGuid().ToString();
    context.Request.Headers.TryAdd("X-Correlation-Id", correlationId);

    var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
    var sw = System.Diagnostics.Stopwatch.StartNew();

    await next();

    sw.Stop();

    var endpoint = context.GetEndpoint();
    var routeName = endpoint?.DisplayName ?? "No Route Match";

    logger.LogInformation(
        "Gateway Routing -> Method: {Method}, Path: {Path}, Route: {Route}, Status: {StatusCode}, Duration: {Duration}ms, CorrelationId: {CorrelationId}",
        context.Request.Method,
        context.Request.Path,
        routeName,
        context.Response.StatusCode,
        sw.ElapsedMilliseconds,
        correlationId);
});

app.UseAuthentication();
app.UseAuthorization();

app.MapReverseProxy();

app.Run();