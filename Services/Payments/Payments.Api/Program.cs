using System.Reflection;
using Microsoft.OpenApi.Models;
using Payments.Api;
using Platform.Security;
using Platform.ServiceDefaults.Correlation;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Логування, трасування, health checks, service discovery — зі спільного ServiceDefaults (Лаб. 05).
builder.AddServiceDefaults();

// Лаб. 09: payments-api — Resource Server з найчутливішими permissions; доступ лише в ролі admin (див. матрицю в README).
builder.AddPlatformSecurity(Permissions.Payments.Resource);

builder.Services.AddSingleton<PaymentStore>();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "QPQ Payments API", Version = "v1", Description = "Stub payments service (Lab 09): admin-only resource." });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
        Description = "Access token (Jwt / IdentityServer / Keycloak, залежно від Auth:Mode)."
    });
    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml"));
});

var app = builder.Build();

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
