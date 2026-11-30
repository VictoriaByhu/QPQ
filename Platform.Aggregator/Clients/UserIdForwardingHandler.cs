using Platform.Security;

namespace Platform.Aggregator.Clients;

/// <summary>
/// Puts the user the call acts for into the x-user-id metadata. The services read it only because the aggregator
/// calls them with its own service token, which has no user of its own.
/// </summary>
public sealed class UserIdForwardingHandler(IHttpContextAccessor httpContextAccessor) : DelegatingHandler
{
    public const string HeaderName = ForwardedUser.HeaderName;
    public const string ParticipantItemKey = "Aggregator.ParticipantUserId";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext;
        var userId = context?.Items[ParticipantItemKey] as string
                     ?? (context is null ? null : ForwardedUser.Find(context)?.ToString("D"));

        if (!string.IsNullOrWhiteSpace(userId) && !request.Headers.Contains(HeaderName))
            request.Headers.TryAddWithoutValidation(HeaderName, userId);

        return base.SendAsync(request, cancellationToken);
    }
}
