using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.Aggregator.Auth;

public class ClientCredentialsTokenHandler(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<ClientCredentialsTokenHandler> logger) : DelegatingHandler
{
    private string? _cachedToken;
    private DateTime _expiresAt = DateTime.MinValue;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await GetAccessTokenAsync(cancellationToken);
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await base.SendAsync(request, cancellationToken);
    }

    private async Task<string?> GetAccessTokenAsync(CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(_cachedToken) && DateTime.UtcNow < _expiresAt.AddSeconds(-30))
            return _cachedToken;

        var authority = configuration["IdentityServer:Authority"] ?? "http://identityserver";
        var client = httpClientFactory.CreateClient("IdentityServerTokenClient");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "aggregator_service",
            ["client_secret"] = "aggregator_secret",
            ["scope"] = "orders_api products_api reviews_api reviews.read"
        });

        try
        {
            var response = await client.PostAsync($"{authority}/connect/token", form, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Failed to obtain Client Credentials token. Status: {StatusCode}", response.StatusCode);
                return null;
            }

            var payload = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: ct);
            if (payload is null || string.IsNullOrEmpty(payload.AccessToken))
                return null;

            _cachedToken = payload.AccessToken;
            _expiresAt = DateTime.UtcNow.AddSeconds(payload.ExpiresIn);
            return _cachedToken;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error requesting Client Credentials token from IdentityServer");
            return null;
        }
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = string.Empty;

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }
}