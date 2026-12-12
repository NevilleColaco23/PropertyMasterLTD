using System.Collections.Concurrent;
using Azure.Messaging.ServiceBus;
using Messaging.Shared;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace PropertyMaster.WebApi.Messaging_Queue
{
    /// <summary>
    /// Sends JSON messages to Service Bus. Registered once (Startup.ConfigureServices) as a singleton, so the client
    /// and its connection are shared by all requests. Never logs message bodies: they hold user data.
    /// </summary>
    public class ServiceBusPublisher : IServiceBusPublisher, IAsyncDisposable
    {
        private readonly ServiceBusClient? _client;
        private readonly ILogger<ServiceBusPublisher> _logger;
        // One sender (and AMQP link) per queue, reused across messages.
        private readonly ConcurrentDictionary<string, ServiceBusSender> _senders = new();

        public ServiceBusPublisher(IOptions<ServiceBusOptions> options, ILogger<ServiceBusPublisher> logger)
        {
            _logger = logger;

            // No connection string (local dev, or Service Bus not switched on yet): no client is built and
            // IsConfigured is false, so callers store logs directly instead.
            if (!options.Value.IsConfigured) return;

            // Short, bounded retries so an unreachable namespace fails fast; the caller also has its own timeout
            // and falls back to a direct MongoDB write.
            _client = new ServiceBusClient(options.Value.ConnectionString, new ServiceBusClientOptions
            {
                RetryOptions = new ServiceBusRetryOptions
                {
                    MaxRetries = 1,
                    TryTimeout = TimeSpan.FromSeconds(5),
                    Delay = TimeSpan.FromMilliseconds(500),
                    MaxDelay = TimeSpan.FromSeconds(2)
                }
            });
        }

        public bool IsConfigured => _client != null;

        public async Task SendAsync<T>(T message, string queueName, string messageId, CancellationToken cancellationToken = default)
        {
            if (_client == null)
                throw new InvalidOperationException("Service Bus is not configured (ServiceBus:ConnectionString is empty).");
            if (string.IsNullOrWhiteSpace(messageId))
                throw new ArgumentException("Every message needs a MessageId.", nameof(messageId));

            var sender = _senders.GetOrAdd(queueName, name => _client.CreateSender(name));
            var sbMessage = new ServiceBusMessage(BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(message, MessagingJson.Options)))
            {
                ContentType = "application/json",
                MessageId = messageId,
                Subject = typeof(T).Name
            };

            // Errors propagate: the caller decides what to do with a message that couldn't be sent.
            await sender.SendMessageAsync(sbMessage, cancellationToken);
            _logger.LogDebug("Sent message {MessageId} to Service Bus queue '{Queue}'", messageId, queueName);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var sender in _senders.Values)
            {
                await sender.DisposeAsync();
            }

            if (_client != null)
            {
                await _client.DisposeAsync();
            }
        }
    }
}
