using System.Text.Json;

namespace Messaging.Shared
{
    /// <summary>The JSON settings every Service Bus sender and receiver uses, so both sides read the same shape.</summary>
    public static class MessagingJson
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNameCaseInsensitive = true
        };
    }
}
