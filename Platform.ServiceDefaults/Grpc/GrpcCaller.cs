using Grpc.Core;
using Platform.Security;

namespace Platform.ServiceDefaults.Grpc;

public static class GrpcCaller
{
    public const string UserIdMetadataKey = ForwardedUser.MetadataKey;

    /// <summary>
    /// The user a call acts for: from the caller's token, or from the x-user-id metadata when the caller is a
    /// service authenticated with its own token (the aggregator's Client Credentials token).
    /// </summary>
    public static Guid GetRequiredUserId(ServerCallContext context)
        => ForwardedUser.Find(context.GetHttpContext())
           ?? throw new RpcException(new Status(StatusCode.Unauthenticated,
               $"No user: the token has no 'user_id'/'sub', or a service token did not forward metadata '{UserIdMetadataKey}'."));
}
