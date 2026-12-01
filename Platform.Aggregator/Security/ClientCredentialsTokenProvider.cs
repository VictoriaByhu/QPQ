using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Platform.Aggregator.Security;

/// <summary>
/// Лаб. 09, частина 2: Aggregator — це сервіс без користувача, тому в IdentityServer він отримує токен за потоком
/// Client Credentials (клієнт <c>aggregator_service</c>). Токен кешується до закінчення строку дії (з запасом) і
/// додається до вихідних викликів до Catalog / UserSkills / Matching. У токені немає claim "sub", лише "client_id" і scopes.
/// </summary>
public sealed class ClientCredentialsTokenProvider(HttpClient http, IConfiguration configuration, TimeProvider time)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private string? token;
    private DateTimeOffset expiresAt;

    public async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (token is not null && time.GetUtcNow() < expiresAt) return token;

        await gate.WaitAsync(ct);
        try
        {
            if (token is not null && time.GetUtcNow() < expiresAt) return token;

            var authority = (configuration["Auth:Authority"] ?? "http://localhost:5100").TrimEnd('/');
            using var response = await http.PostAsync($"{authority}/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = configuration["Auth:ClientCredentials:ClientId"] ?? "aggregator_service",
                ["client_secret"] = configuration["Auth:ClientCredentials:ClientSecret"] ?? "aggregator-dev-secret",
                ["scope"] = configuration["Auth:ClientCredentials:Scope"] ?? "catalog.read userskills.read matches.read"
            }), ct);
            response.EnsureSuccessStatusCode();

            var body = await response.Content.ReadFromJsonAsync<TokenResponse>(ct)
                ?? throw new InvalidOperationException("IdentityServer returned an empty token response.");

            token = body.AccessToken;
            expiresAt = time.GetUtcNow().AddSeconds(Math.Max(body.ExpiresIn - 60, 30));   // оновлюємо за хвилину до кінця
            return token;
        }
        finally
        {
            gate.Release();
        }
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}

/// <summary>Додає Bearer-токен Aggregator-а до кожного вихідного запиту (HTTP і gRPC).</summary>
public sealed class ClientCredentialsHandler(ClientCredentialsTokenProvider provider) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await provider.GetTokenAsync(ct));
        return await base.SendAsync(request, ct);
    }
}
