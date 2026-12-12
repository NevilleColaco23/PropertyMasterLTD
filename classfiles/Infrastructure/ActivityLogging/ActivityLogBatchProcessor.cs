using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Infrastructure.ActivityLogging
{
    /// <summary>A received Service Bus message, reduced to what the processor needs (no Functions types, so it can be tested).</summary>
    public sealed record ReceivedActivityMessage(string? MessageId, BinaryData Body, int DeliveryCount);

    public enum MessageSettlement
    {
        /// <summary>Saved, or already saved before: remove it from the queue.</summary>
        Complete,
        /// <summary>Can never be saved (invalid): move it to the dead-letter queue now.</summary>
        DeadLetter,
        /// <summary>
        /// Not saved this time: leave it unsettled. Its lock expires (5 minutes) and it is delivered again; after the
        /// queue's max delivery count Service Bus dead-letters it.
        /// </summary>
        Retry
    }

    public sealed record MessageDecision(int Index, MessageSettlement Settlement, string? Reason = null, string? Description = null);

    /// <summary>
    /// AccessLogFunction's logic for one batch: read and check each message, save the valid ones with a single bulk
    /// insert, and say how to settle each message. Retried and repeated messages are safe: a MessageId already
    /// saved counts as done.
    /// </summary>
    public class ActivityLogBatchProcessor
    {
        public const string InvalidMessageReason = "InvalidActivityLog";

        private readonly IActivityLogBatchStore _store;
        private readonly ILogger<ActivityLogBatchProcessor> _logger;

        public ActivityLogBatchProcessor(IActivityLogBatchStore store, ILogger<ActivityLogBatchProcessor> logger)
        {
            _store = store;
            _logger = logger;
        }

        /// <summary>Returns one decision per message, in the order of <paramref name="messages"/>.</summary>
        public async Task<IReadOnlyList<MessageDecision>> ProcessAsync(IReadOnlyList<ReceivedActivityMessage> messages, CancellationToken cancellationToken = default)
        {
            var decisions = new MessageDecision?[messages.Count];
            var toSave = new List<(int Index, UserActivityLog Log)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < messages.Count; i++)
            {
                var log = ActivityLogMessage.TryRead(messages[i].Body, messages[i].MessageId, out var problem);
                if (log == null)
                {
                    // Never the body: it holds user data
                    _logger.LogWarning("Dead-lettering message {MessageId}: {Problem}", messages[i].MessageId, problem);
                    decisions[i] = new MessageDecision(i, MessageSettlement.DeadLetter, InvalidMessageReason, problem);
                }
                else if (!seen.Add(log.MessageId!))
                {
                    decisions[i] = new MessageDecision(i, MessageSettlement.Complete);   // the same record twice in one batch
                }
                else
                {
                    toSave.Add((i, log));
                }
            }

            var stored = 0; var duplicates = 0; var failed = 0;
            if (toSave.Count > 0)
            {
                IReadOnlyList<BatchInsertOutcome> outcomes;
                try
                {
                    outcomes = await _store.InsertAsync(toSave.Select(x => x.Log).ToList(), cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Saving a batch of {Count} activity log(s) failed; they will be retried", toSave.Count);
                    outcomes = Enumerable.Repeat(BatchInsertOutcome.Failed, toSave.Count).ToList();
                }

                for (var k = 0; k < toSave.Count; k++)
                {
                    var outcome = k < outcomes.Count ? outcomes[k] : BatchInsertOutcome.Failed;
                    if (outcome == BatchInsertOutcome.Stored) stored++;
                    else if (outcome == BatchInsertOutcome.Duplicate) duplicates++;
                    else failed++;

                    decisions[toSave[k].Index] = new MessageDecision(toSave[k].Index,
                        outcome == BatchInsertOutcome.Failed ? MessageSettlement.Retry : MessageSettlement.Complete);
                }
            }

            var deadLettered = decisions.Count(d => d!.Settlement == MessageSettlement.DeadLetter);
            _logger.LogInformation(
                "Activity log batch of {Count}: {Stored} stored, {Duplicates} already stored, {DeadLettered} dead-lettered, {Failed} left for retry",
                messages.Count, stored, duplicates + (messages.Count - toSave.Count - deadLettered), deadLettered, failed);

            return decisions.Select(d => d!).ToList();
        }
    }
}
