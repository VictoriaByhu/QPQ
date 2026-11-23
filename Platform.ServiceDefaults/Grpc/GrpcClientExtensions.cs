using Grpc.Core;
using Grpc.Net.Client.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.ServiceDefaults.Resilience;

namespace Platform.ServiceDefaults.Grpc;

/// <summary>Параметри вбудованої retry-політики gRPC-клієнта (повтори за gRPC-статусами).</summary>
public sealed record GrpcRetrySettings(
    int MaxAttempts,
    TimeSpan InitialBackoff,
    TimeSpan MaxBackoff,
    params StatusCode[] RetryableStatusCodes);

public static class GrpcClientExtensions
{
    /// <summary>
    /// gRPC-клієнт із двома рівнями відмовостійкості.
    /// 1) HTTP-обробник (Polly) повторює лише збої транспорту: розрив з'єднання, таймаут, HTTP 5xx/408/429.
    ///    gRPC-помилки (Unavailable, DeadlineExceeded) приходять у трейлерах відповіді з HTTP 200, тому цей рівень їх не бачить.
    /// 2) Вбудована retry-політика каналу (ServiceConfig) повторює виклик за gRPC-статусами з експоненційною затримкою.
    /// Викликаються лише read-методи, тож POST повторювати безпечно (disableRetryForUnsafeMethods = false).
    /// </summary>
    public static IHttpClientBuilder AddResilientGrpcClient<TClient>(
        this IServiceCollection services, Uri address, ResilienceProfile profile, GrpcRetrySettings retry)
        where TClient : class
    {
        return services
            .AddGrpcClient<TClient>(o => o.Address = address)
            .ConfigureChannel(channel => channel.ServiceConfig = CreateServiceConfig(retry))
            .AddPlatformResilience(profile, disableRetryForUnsafeMethods: false);
    }

    internal static ServiceConfig CreateServiceConfig(GrpcRetrySettings retry)
    {
        var policy = new RetryPolicy
        {
            MaxAttempts = retry.MaxAttempts,
            InitialBackoff = retry.InitialBackoff,
            MaxBackoff = retry.MaxBackoff,
            BackoffMultiplier = 2
        };
        foreach (var code in retry.RetryableStatusCodes) policy.RetryableStatusCodes.Add(code);

        return new ServiceConfig
        {
            MethodConfigs = { new MethodConfig { Names = { MethodName.Default }, RetryPolicy = policy } },
            // Throttling: якщо сервіс масово відмовляє, повтори припиняються самі — не добиваємо його навантаженням.
            RetryThrottling = new RetryThrottlingPolicy { MaxTokens = 10, TokenRatio = 0.1 }
        };
    }
}
