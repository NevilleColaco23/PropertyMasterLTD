namespace Messaging.Shared
{
    /// <summary>The <c>ServiceBus</c> configuration section.</summary>
    public class ServiceBusOptions
    {
        /// <summary>Empty (or a "&lt;...&gt;" placeholder) means Service Bus is off: logs are written straight to MongoDB.</summary>
        public string ConnectionString { get; set; } = string.Empty;

        /// <summary>The queue activity logs go to. AccessLogFunction listens on the same setting.</summary>
        public string AccessLogQueueName { get; set; } = ServiceBusQueueNames.AccessLog;

        /// <summary>
        /// How long a request waits for Service Bus to accept a log before writing it to MongoDB instead.
        /// </summary>
        public double SendTimeoutSeconds { get; set; } = 3;

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(ConnectionString) && !ConnectionString.TrimStart().StartsWith("<");
    }
}
