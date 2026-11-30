using Platform.Security;

namespace Sessions.Api.Services;

public interface ICurrentUser
{
    Guid UserId { get; }
}

/// <summary>The user from the access token (<c>user_id</c> / <c>sub</c>), or the one a service token forwards.</summary>
public sealed class HttpContextCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid UserId => ForwardedUser.GetRequired(
        accessor.HttpContext ?? throw new UnauthorizedAccessException("No active HTTP context."));
}
