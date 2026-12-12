namespace Messaging.Shared
{
    /// <summary>Central registry of Azure Service Bus queue names used across services.</summary>
    public static class ServiceBusQueueNames
    {
        /// <summary>
        /// Default for the <c>ServiceBus:AccessLogQueueName</c> setting, which the API (sender) and AccessLogFunction
        /// (receiver) both read, so they can't point at different queues.
        /// </summary>
        public const string AccessLog = "activity-log";
    }
}
