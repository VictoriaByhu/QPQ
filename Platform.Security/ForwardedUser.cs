using Microsoft.AspNetCore.Http;

namespace Platform.Security;

/// <summary>
/// The user a request acts for. A user token names the user itself (<c>user_id</c> / <c>sub</c>); a service token
/// (aggregator, Client Credentials) names nobody and passes the user in the X-User-Id header or the x-user-id gRPC
/// metadata. That value is read only for a service token, so a user cannot act for someone else with it.
/// </summary>
public static class ForwardedUser
{
    public const string HeaderName = "X-User-Id";

    /// <summary>gRPC metadata keys are lower case; over HTTP/2 this is the same header.</summary>
    public const string MetadataKey = "x-user-id";

    public static Guid? Find(HttpContext context)
        => context.User.FindUserId(() => context.Request.Headers[HeaderName].FirstOrDefault());

    public static Guid GetRequired(HttpContext context)
        => Find(context) ?? throw new UnauthorizedAccessException(
            "User identity is missing. A user token needs 'user_id' or 'sub'; a service token must forward X-User-Id.");
}
