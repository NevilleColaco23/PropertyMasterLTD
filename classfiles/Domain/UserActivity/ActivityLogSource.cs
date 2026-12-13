namespace PropertyMaster.Domain.UserActivity
{
    /// <summary>
    /// How an activity-log record reached the database (<see cref="UserActivityLog.Source"/>). Set by the code that
    /// writes the record, never by the caller, so it always says what really happened.
    /// </summary>
    public static class ActivityLogSource
    {
        /// <summary>Service Bus isn't configured: the API wrote the record straight to MongoDB.</summary>
        public const string Direct = "Direct";

        /// <summary>
        /// Service Bus is configured, but sending failed or took too long, so the API wrote the record straight to
        /// MongoDB instead.
        /// </summary>
        public const string DirectFallback = "DirectFallback";

        /// <summary>The API sent the record to Service Bus and AccessLogFunction saved it.</summary>
        public const string ServiceBus = "ServiceBus";
    }
}
