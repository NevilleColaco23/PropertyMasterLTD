using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Messaging.Shared;
using Messaging.Shared.Models;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Infrastructure.ActivityLogging
{
    /// <summary>
    /// Maps an activity-log record to the Service Bus message (API side) and back (AccessLogFunction), so the two
    /// can't disagree on a field. Every field travels except the id, which the receiver takes from the counter.
    /// </summary>
    public static class ActivityLogMessage
    {
        public static UserActivityEvent ToEvent(UserActivityLog log) => new()
        {
            MessageId = log.MessageId ?? string.Empty,
            UserId = log.UserId,
            Username = log.Username ?? string.Empty,
            ActivityType = (int)log.ActivityType,
            EntityType = log.EntityType,
            EntityId = log.EntityId,
            Action = log.Action ?? string.Empty,
            DisplayMessage = log.DisplayMessage,
            Timestamp = log.Timestamp,
            IPAddress = log.IPAddress,
            UserAgent = log.UserAgent,
            SessionId = log.SessionId,
            IsSuccess = log.IsSuccess,
            ErrorMessage = log.ErrorMessage,
            StackTrace = log.StackTrace,
            DurationMs = log.DurationMs,
            Module = log.Module,
            PropertyId = log.PropertyId,
            Origin = log.Origin,
            Metadata = log.Metadata?.ToDictionary(kv => kv.Key, kv => (object?)kv.Value)
        };

        /// <summary>
        /// Reads a message body. Returns null, with the reason, when it is not a valid activity log: such a message
        /// can never be saved and is dead-lettered instead of retried.
        /// </summary>
        public static UserActivityLog? TryRead(BinaryData body, string? serviceBusMessageId, out string? problem)
        {
            UserActivityEvent? e;
            try
            {
                e = body.ToObjectFromJson<UserActivityEvent>(MessagingJson.Options);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
            {
                // Only the exception type: the message text can quote the body
                problem = $"The body is not valid activity-log JSON ({ex.GetType().Name}).";
                return null;
            }

            problem = Validate(e);
            if (problem != null) return null;

            // The event's id and the Service Bus MessageId are the same when the API sent it; prefer the event's
            var messageId = !string.IsNullOrWhiteSpace(e!.MessageId) ? e.MessageId : serviceBusMessageId;
            if (string.IsNullOrWhiteSpace(messageId))
            {
                problem = "The message has no MessageId, so it could be stored twice.";
                return null;
            }

            return ToLog(e, messageId);
        }

        private static string? Validate(UserActivityEvent? e)
        {
            if (e == null) return "The body is empty or null.";
            if (!Enum.IsDefined(typeof(ActivityType), e.ActivityType)) return $"Unknown ActivityType {e.ActivityType}.";
            if (string.IsNullOrWhiteSpace(e.Action)) return "Action is missing.";
            if (e.Timestamp == default) return "Timestamp is missing.";
            return null;
        }

        private static UserActivityLog ToLog(UserActivityEvent e, string messageId) => new()
        {
            MessageId = messageId,
            // Only AccessLogFunction reads messages, so a record built here always arrived through Service Bus
            Source = ActivityLogSource.ServiceBus,
            UserId = e.UserId,
            Username = e.Username,
            ActivityType = (ActivityType)e.ActivityType,
            EntityType = e.EntityType,
            EntityId = e.EntityId,
            Action = e.Action,
            DisplayMessage = e.DisplayMessage,
            // Sent as UTC ("...Z"); a timestamp without a zone is taken as UTC too
            Timestamp = e.Timestamp.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(e.Timestamp, DateTimeKind.Utc)
                : e.Timestamp.ToUniversalTime(),
            IPAddress = e.IPAddress,
            UserAgent = e.UserAgent,
            SessionId = e.SessionId,
            IsSuccess = e.IsSuccess,
            ErrorMessage = e.ErrorMessage,
            StackTrace = e.StackTrace,
            DurationMs = e.DurationMs,
            Module = e.Module,
            PropertyId = e.PropertyId,
            Origin = string.IsNullOrWhiteSpace(e.Origin) ? "Server" : e.Origin,
            Metadata = e.Metadata?.ToDictionary(kv => kv.Key, kv => FromJson(kv.Value)!)
        };

        /// <summary>
        /// Turns a received metadata value (a JsonElement) back into the plain value a direct write would have saved:
        /// string, int/long/double, bool, null, a list, or a nested dictionary.
        /// </summary>
        public static object? FromJson(object? value)
        {
            if (value is not JsonElement json) return value;

            switch (json.ValueKind)
            {
                case JsonValueKind.String: return json.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number:
                    if (json.TryGetInt32(out var i)) return i;
                    if (json.TryGetInt64(out var l)) return l;
                    return json.GetDouble();
                case JsonValueKind.Array: return json.EnumerateArray().Select(x => FromJson(x)).ToList();
                case JsonValueKind.Object: return json.EnumerateObject().ToDictionary(p => p.Name, p => FromJson(p.Value));
                default: return null;
            }
        }
    }
}
