using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Polly;

namespace Platform.ServiceDefaults.Resilience;

#pragma warning disable EXTEXP0001   // RemoveAllResilienceHandlers — офіційний спосіб замінити стандартний обробник (Microsoft Learn)

public static class ResilienceExtensions
{
    /// <summary>
    /// Замінює стандартний resilience-обробник з ConfigureHttpClientDefaults на обробник із параметрами профілю.
    /// Спершу видаляються всі наявні обробники — інакше вони нашарувалися б (retry поверх retry) і час очікування
    /// множився б. Переходи circuit breaker і повтори логуються з назвою клієнта та профілю.
    /// </summary>
    /// <param name="disableRetryForUnsafeMethods">
    /// true (типово) — POST/PUT/DELETE не повторюються, щоб не продублювати зміну. gRPC завжди йде методом POST,
    /// тому для клієнтів, що викликають лише ідемпотентні read-методи, передається false.
    /// </param>
    public static IHttpClientBuilder AddPlatformResilience(
        this IHttpClientBuilder http, ResilienceProfile profile, bool disableRetryForUnsafeMethods = true)
    {
        http.RemoveAllResilienceHandlers();

        http.AddStandardResilienceHandler(o =>
            {
                o.Retry.MaxRetryAttempts = profile.MaxRetryAttempts;
                o.Retry.Delay = profile.RetryDelay;
                o.Retry.BackoffType = DelayBackoffType.Exponential;
                o.Retry.UseJitter = true;                          // розсинхронізує повтори різних клієнтів (thundering herd)
                if (disableRetryForUnsafeMethods) o.Retry.DisableForUnsafeHttpMethods();

                o.CircuitBreaker.FailureRatio = profile.FailureRatio;
                o.CircuitBreaker.MinimumThroughput = profile.MinimumThroughput;
                o.CircuitBreaker.SamplingDuration = profile.SamplingDuration;
                o.CircuitBreaker.BreakDuration = profile.BreakDuration;

                o.AttemptTimeout.Timeout = profile.AttemptTimeout;
                o.TotalRequestTimeout.Timeout = profile.TotalTimeout;
            })
            .Configure((o, sp) =>
            {
                var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Platform.Resilience");
                var client = http.Name;

                o.Retry.OnRetry = args =>
                {
                    log.LogWarning("Retry {Attempt} for {Client} ({Profile}) after {Delay} ms: {Reason}",
                        args.AttemptNumber + 1, client, profile.Name, (int)args.RetryDelay.TotalMilliseconds,
                        args.Outcome.Exception?.Message ?? args.Outcome.Result?.StatusCode.ToString());
                    return ValueTask.CompletedTask;
                };
                o.CircuitBreaker.OnOpened = args =>
                {
                    log.LogError("Circuit OPENED for {Client} ({Profile}) for {Duration} s",
                        client, profile.Name, args.BreakDuration.TotalSeconds);
                    return ValueTask.CompletedTask;
                };
                o.CircuitBreaker.OnHalfOpened = _ =>
                {
                    log.LogInformation("Circuit HALF-OPEN for {Client} ({Profile}): trial request allowed", client, profile.Name);
                    return ValueTask.CompletedTask;
                };
                o.CircuitBreaker.OnClosed = _ =>
                {
                    log.LogInformation("Circuit CLOSED for {Client} ({Profile})", client, profile.Name);
                    return ValueTask.CompletedTask;
                };
            });

        return http;
    }
}
