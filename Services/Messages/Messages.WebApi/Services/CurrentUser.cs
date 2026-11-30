using Platform.Security;

namespace Messages.WebApi.Services;

public interface ICurrentUser
{
    string UserId { get; }
}

/// <summary>The user from the access token (<c>user_id</c> / <c>sub</c>), or the one a service token forwards.</summary>
public sealed class HttpContextCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public string UserId => ForwardedUser.GetRequired(
        accessor.HttpContext ?? throw new UnauthorizedAccessException("No active HTTP context.")).ToString("D");
}
