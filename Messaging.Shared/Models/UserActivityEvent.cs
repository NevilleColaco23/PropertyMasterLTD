namespace Messaging.Shared.Models
{
    /// <summary>
    /// An activity-log record on its way to MongoDB through the Service Bus queue. It carries every field of
    /// <c>UserActivityLog</c> except the id, which AccessLogFunction takes from the counter when it saves the record.
    /// Mapped both ways by <c>ActivityLogMessage</c> (Infrastructure).
    /// </summary>
    public class UserActivityEvent
    {
        /// <summary>Unique per record; also the Service Bus MessageId. A record is stored once per MessageId.</summary>
        public string MessageId { get; set; } = string.Empty;

        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;

        /// <summary>
        /// Numeric value of PropertyMaster.Domain.UserActivity.ActivityType, kept as an int so this contract doesn't
        /// depend on the domain.
        /// </summary>
        public int ActivityType { get; set; }

        public string? EntityType { get; set; }
        public int? EntityId { get; set; }
        public string Action { get; set; } = string.Empty;
        public string? DisplayMessage { get; set; }
        public DateTime Timestamp { get; set; }
        public string? IPAddress { get; set; }
        public string? UserAgent { get; set; }
        public string? SessionId { get; set; }
        public bool IsSuccess { get; set; } = true;
        public string? ErrorMessage { get; set; }
        public string? StackTrace { get; set; }
        public long? DurationMs { get; set; }
        public string? Module { get; set; }
        public int? PropertyId { get; set; }
        public string? Origin { get; set; }

        /// <summary>
        /// Free-form details (strings, numbers, nested objects). Received as JSON elements, which the receiver turns
        /// back into plain values before saving.
        /// </summary>
        public Dictionary<string, object?>? Metadata { get; set; }
    }
}
