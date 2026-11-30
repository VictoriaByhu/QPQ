namespace Platform.Security.Authorization;

/// <summary>
/// Permissions checked by <see cref="RequirePermissionAttribute"/>. The names match the Keycloak authorization scopes,
/// so an RPT permission is compared as is.
/// </summary>
public static class Permissions
{
    public static class Swaps
    {
        public const string Read = "swaps:read";
        public const string Create = "swaps:create";
        public const string Update = "swaps:update";
        public const string Delete = "swaps:delete";
        public const string Approve = "swaps:approve";

        /// <summary>Reject, cancel or complete a swap: what a participant does with their own swap.</summary>
        public const string Respond = "swaps:respond";

        public static readonly string[] All = [Read, Create, Update, Delete, Approve, Respond];
    }

    public static class Sessions
    {
        public const string Read = "sessions:read";
        public const string Create = "sessions:create";
        public const string Update = "sessions:update";
        public const string Delete = "sessions:delete";

        /// <summary>Complete a session and record its outcome.</summary>
        public const string Publish = "sessions:publish";

        public static readonly string[] All = [Read, Create, Update, Delete, Publish];
    }

    public static class Payments
    {
        public const string Read = "payments:read";
        public const string Process = "payments:process";
        public const string Refund = "payments:refund";

        public static readonly string[] All = [Read, Process, Refund];
    }

    public static class Messages
    {
        public const string Read = "messages:read";
        public const string Write = "messages:write";

        public static readonly string[] All = [Read, Write];
    }
}
