using System.Net;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Platform.ServiceDefaults.Grpc;
using Platform.ServiceDefaults.Resilience;
using Polly.CircuitBreaker;

namespace Platform.Tests;

public class ResilienceTests
{
    private sealed class CountingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    /// <summary>Те саме, що робить ServiceDefaults: стандартний обробник для всіх клієнтів, потім профіль замість нього.</summary>
    private static HttpClient CreateClient(ResilienceProfile profile, CountingHandler handler, bool disableUnsafeRetry = true)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());
        services.AddHttpClient("test")
            .AddPlatformResilience(profile, disableUnsafeRetry)
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient("test");
    }

    // У тестах затримки мінімальні, щоб повтори не гальмували прогін; решта параметрів профілю — справжні.
    private static ResilienceProfile Fast(ResilienceProfile p) => p with { RetryDelay = TimeSpan.FromMilliseconds(1) };

    public static TheoryData<string> ProfileNames => new() { "critical", "non-critical", "best-effort" };

    private static ResilienceProfile ByName(string name) => name switch
    {
        "critical" => ResilienceProfile.Critical,
        "non-critical" => ResilienceProfile.NonCritical,
        _ => ResilienceProfile.BestEffort
    };

    [Theory, MemberData(nameof(ProfileNames))]
    public async Task EveryProfile_PassesPollyOptionsValidation_AndSucceeds(string name)
    {
        // Валідація параметрів (SamplingDuration ≥ 2 × AttemptTimeout тощо) спрацьовує під час першого запиту.
        var handler = new CountingHandler(HttpStatusCode.OK);
        var response = await CreateClient(ByName(name), handler).GetAsync("http://svc/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Theory, MemberData(nameof(ProfileNames))]
    public async Task Get_IsRetried_ExactlyMaxRetryAttemptsTimes_WithoutLayeredHandlers(string name)
    {
        // Якби стандартний обробник з ServiceDefaults лишився, повторів було б (3 + 1) × (N + 1), а не N + 1.
        var profile = Fast(ByName(name));
        var handler = new CountingHandler(HttpStatusCode.ServiceUnavailable);

        var response = await CreateClient(profile, handler).GetAsync("http://svc/");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(profile.MaxRetryAttempts + 1, handler.Calls);
    }

    [Fact]
    public async Task Post_IsNotRetried_WhenUnsafeMethodsAreDisabled()
    {
        // Повтор POST міг би двічі створити ресурс — для небезпечних методів повтори вимкнені.
        var handler = new CountingHandler(HttpStatusCode.ServiceUnavailable);

        await CreateClient(Fast(ResilienceProfile.Critical), handler)
            .PostAsync("http://svc/", new StringContent("{}"));

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Post_IsRetried_ForIdempotentGrpcClients()
    {
        // gRPC завжди йде методом POST; клієнти Aggregator викликають лише read-методи, тому повтори дозволені.
        var profile = Fast(ResilienceProfile.NonCritical);
        var handler = new CountingHandler(HttpStatusCode.ServiceUnavailable);

        await CreateClient(profile, handler, disableUnsafeRetry: false)
            .PostAsync("http://svc/", new StringContent("{}"));

        Assert.Equal(profile.MaxRetryAttempts + 1, handler.Calls);
    }

    [Fact]
    public async Task CircuitBreaker_Opens_AndRejectsRequestsWithoutCallingService()
    {
        var profile = Fast(ResilienceProfile.NonCritical) with { MinimumThroughput = 4, FailureRatio = 0.5, BreakDuration = TimeSpan.FromSeconds(30) };
        var handler = new CountingHandler(HttpStatusCode.ServiceUnavailable);
        var client = CreateClient(profile, handler);

        var opened = false;
        for (var i = 0; i < 20 && !opened; i++)
        {
            try { await client.GetAsync("http://svc/"); }
            catch (BrokenCircuitException) { opened = true; }
        }
        Assert.True(opened, "circuit breaker should open after repeated failures");

        var callsWhenOpened = handler.Calls;
        await Assert.ThrowsAsync<BrokenCircuitException>(() => client.GetAsync("http://svc/"));
        Assert.Equal(callsWhenOpened, handler.Calls);    // fail-fast: сервіс не навантажується, поки ланцюг розімкнений
    }

    [Fact]
    public void Profiles_ReflectServiceCriticality()
    {
        var (critical, optional, bestEffort) = (ResilienceProfile.Critical, ResilienceProfile.NonCritical, ResilienceProfile.BestEffort);

        Assert.True(critical.MaxRetryAttempts > optional.MaxRetryAttempts && optional.MaxRetryAttempts >= bestEffort.MaxRetryAttempts);
        Assert.True(critical.FailureRatio < optional.FailureRatio && optional.FailureRatio < bestEffort.FailureRatio);   // критичний розмикається чутливіше
        Assert.True(critical.TotalTimeout > optional.TotalTimeout && optional.TotalTimeout > bestEffort.TotalTimeout);

        foreach (var p in new[] { critical, optional, bestEffort })
        {
            Assert.True(p.SamplingDuration >= p.AttemptTimeout * 2, $"{p.Name}: SamplingDuration must be ≥ 2 × AttemptTimeout");

            // Загальний таймаут вміщує всі спроби й затримки між ними (експоненційно: d, 2d, 4d, ...): інакше останні повтори
            // обриваються ззовні, не потрапляють у вибірку circuit breaker, і ланцюг не розмикається.
            var delays = Enumerable.Range(0, p.MaxRetryAttempts).Sum(i => p.RetryDelay.TotalSeconds * Math.Pow(2, i));
            var needed = p.AttemptTimeout.TotalSeconds * (p.MaxRetryAttempts + 1) + delays;
            Assert.True(p.TotalTimeout.TotalSeconds >= needed, $"{p.Name}: total timeout {p.TotalTimeout.TotalSeconds} s < {needed:0.0} s needed for all attempts");
        }
    }

    [Fact]
    public void GrpcRetry_IsConfiguredByStatusCodes()
    {
        var config = GrpcClientExtensions.CreateServiceConfig(
            new GrpcRetrySettings(3, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(2), StatusCode.Unavailable, StatusCode.ResourceExhausted));

        var retry = Assert.Single(config.MethodConfigs).RetryPolicy!;
        Assert.Equal(3, retry.MaxAttempts);
        Assert.Equal(2.0, retry.BackoffMultiplier);
        Assert.Contains(StatusCode.Unavailable, retry.RetryableStatusCodes);
        Assert.Contains(StatusCode.ResourceExhausted, retry.RetryableStatusCodes);
        Assert.NotNull(config.RetryThrottling);
    }
}
