using Azure.Messaging.ServiceBus;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using PropertyMaster.Infrastructure.ActivityLogging;

namespace AccessLogFunction.Functions
{
    /// <summary>
    /// Saves activity logs from the Service Bus queue to MongoDB, a batch at a time (batch size and wait time are in
    /// host.json). The work is done by <see cref="ActivityLogBatchProcessor"/>; this class only settles the messages:
    /// - saved or already saved: complete;
    /// - invalid: dead-letter at once (reason "InvalidActivityLog");
    /// - not saved this time (MongoDB error): left unsettled, so the lock expires and the message comes back. After
    ///   the queue's max delivery count Service Bus dead-letters it.
    /// Message bodies are never logged.
    /// </summary>
    public class AccessLogServiceBusFunction
    {
        private readonly ActivityLogBatchProcessor _processor;
        private readonly ILogger<AccessLogServiceBusFunction> _logger;

        public AccessLogServiceBusFunction(ActivityLogBatchProcessor processor, ILogger<AccessLogServiceBusFunction> logger)
        {
            _processor = processor;
            _logger = logger;
        }

        [Function("AccessLogServiceBusFunction")]
        public async Task Run(
            // The queue name comes from the ServiceBus:AccessLogQueueName setting (app setting
            // ServiceBus__AccessLogQueueName), the same one the API sends to.
            [ServiceBusTrigger("%ServiceBus:AccessLogQueueName%", Connection = "ServiceBusConnection",
                IsBatched = true, AutoCompleteMessages = false)]
            ServiceBusReceivedMessage[] messages,
            ServiceBusMessageActions messageActions,
            CancellationToken cancellationToken)
        {
            var received = messages.Select(m => new ReceivedActivityMessage(m.MessageId, m.Body, m.DeliveryCount)).ToList();
            var decisions = await _processor.ProcessAsync(received, cancellationToken);

            foreach (var decision in decisions)
            {
                var message = messages[decision.Index];
                try
                {
                    switch (decision.Settlement)
                    {
                        case MessageSettlement.Complete:
                            await messageActions.CompleteMessageAsync(message, cancellationToken);
                            break;
                        case MessageSettlement.DeadLetter:
                            await messageActions.DeadLetterMessageAsync(message,
                                deadLetterReason: decision.Reason,
                                deadLetterErrorDescription: decision.Description,
                                cancellationToken: cancellationToken);
                            break;
                        case MessageSettlement.Retry:
                            break;   // let the lock expire: redelivered later
                    }
                }
                catch (Exception ex)
                {
                    // The message comes back; if it was saved, the MessageId index makes the second save a no-op
                    _logger.LogWarning(ex, "Could not settle message {MessageId} ({Settlement})", message.MessageId, decision.Settlement);
                }
            }
        }
    }
}
