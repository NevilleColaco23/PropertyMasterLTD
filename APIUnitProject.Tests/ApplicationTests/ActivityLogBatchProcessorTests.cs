using System.Text;
using System.Text.Json;
using Messaging.Shared;
using Messaging.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.ActivityLogging;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// AccessLogFunction's batch logic: one bulk insert per batch, duplicates (retried batches) are not stored twice,
    /// bad messages are dead-lettered, and a partial failure retries only what wasn't saved.
    /// </summary>
    public class ActivityLogBatchProcessorTests
    {
        private readonly Mock<IActivityLogBatchStore> _store = new();
        private readonly List<IReadOnlyList<UserActivityLog>> _inserts = new();

        private ActivityLogBatchProcessor Processor(Func<IReadOnlyList<UserActivityLog>, IReadOnlyList<BatchInsertOutcome>> outcome)
        {
            _store.Setup(s => s.InsertAsync(It.IsAny<IReadOnlyList<UserActivityLog>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<UserActivityLog> logs, CancellationToken _) =>
                {
                    _inserts.Add(logs);
                    return outcome(logs);
                });
            return new ActivityLogBatchProcessor(_store.Object, NullLogger<ActivityLogBatchProcessor>.Instance);
        }

        private static IReadOnlyList<BatchInsertOutcome> All(IReadOnlyList<UserActivityLog> logs, BatchInsertOutcome o) =>
            logs.Select(_ => o).ToList();

        private static ReceivedActivityMessage Message(string id, Action<UserActivityEvent>? change = null)
        {
            var e = new UserActivityEvent
            {
                MessageId = id, UserId = 1, Username = "jane", ActivityType = (int)ActivityType.Create,
                Action = "Created room", Timestamp = DateTime.UtcNow, Module = "Rooms"
            };
            change?.Invoke(e);
            return new ReceivedActivityMessage(id, BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(e, MessagingJson.Options)), 1);
        }

        private static ReceivedActivityMessage Raw(string? id, string body) => new(id, BinaryData.FromBytes(Encoding.UTF8.GetBytes(body)), 1);

        [Fact]
        public async Task ABatch_IsSavedWithOneInsert_AndEveryMessageCompleted()
        {
            var processor = Processor(logs => All(logs, BatchInsertOutcome.Stored));
            var messages = Enumerable.Range(1, 250).Select(i => Message($"m-{i}")).ToList();

            var decisions = await processor.ProcessAsync(messages);

            var insert = Assert.Single(_inserts);
            Assert.Equal(250, insert.Count);
            Assert.Equal(messages.Select(m => m.MessageId), insert.Select(l => l.MessageId));
            Assert.All(decisions, d => Assert.Equal(MessageSettlement.Complete, d.Settlement));
            Assert.Equal(Enumerable.Range(0, 250), decisions.Select(d => d.Index));
        }

        [Fact]
        public async Task SavedRecords_AreMarkedAsComingThroughServiceBus()
        {
            var processor = Processor(logs => All(logs, BatchInsertOutcome.Stored));

            await processor.ProcessAsync(new[] { Message("m-1"), Message("m-2") });

            Assert.All(Assert.Single(_inserts), l => Assert.Equal(ActivityLogSource.ServiceBus, l.Source));
        }

        [Fact]
        public async Task ARetriedBatch_WhoseRecordsAreAlreadySaved_IsCompletedWithoutStoringThemAgain()
        {
            // The store reports Duplicate when the MessageId index rejects a record that is already there
            var processor = Processor(logs => All(logs, BatchInsertOutcome.Duplicate));

            var decisions = await processor.ProcessAsync(new[] { Message("m-1"), Message("m-2") });

            Assert.All(decisions, d => Assert.Equal(MessageSettlement.Complete, d.Settlement));
        }

        [Fact]
        public async Task TheSameMessageTwiceInOneBatch_IsSavedOnce()
        {
            var processor = Processor(logs => All(logs, BatchInsertOutcome.Stored));

            var decisions = await processor.ProcessAsync(new[] { Message("m-1"), Message("m-1"), Message("m-2") });

            Assert.Equal(new[] { "m-1", "m-2" }, Assert.Single(_inserts).Select(l => l.MessageId));
            Assert.All(decisions, d => Assert.Equal(MessageSettlement.Complete, d.Settlement));
        }

        [Fact]
        public async Task BadMessages_AreDeadLettered_AndTheRestOfTheBatchIsSaved()
        {
            var processor = Processor(logs => All(logs, BatchInsertOutcome.Stored));
            var messages = new[]
            {
                Message("good-1"),
                Raw("not-json", "this is not json"),
                Raw("null-body", "null"),
                Message("bad-type", e => e.ActivityType = 999),
                Message("no-action", e => e.Action = ""),
                Message("no-time", e => e.Timestamp = default),
                Raw(null, "{\"Action\":\"x\",\"ActivityType\":0,\"Timestamp\":\"2026-12-10T00:00:00Z\"}"),   // no MessageId anywhere
                Message("good-2")
            };

            var decisions = await processor.ProcessAsync(messages);

            Assert.Equal(new[] { "good-1", "good-2" }, Assert.Single(_inserts).Select(l => l.MessageId));
            Assert.Equal(MessageSettlement.Complete, decisions[0].Settlement);
            Assert.Equal(MessageSettlement.Complete, decisions[7].Settlement);
            foreach (var d in decisions.Skip(1).Take(6))
            {
                Assert.Equal(MessageSettlement.DeadLetter, d.Settlement);
                Assert.Equal(ActivityLogBatchProcessor.InvalidMessageReason, d.Reason);
                Assert.False(string.IsNullOrWhiteSpace(d.Description));
            }
            Assert.DoesNotContain("this is not json", decisions[1].Description);   // no body text in the reason
        }

        [Fact]
        public async Task OnlyBadMessages_NothingIsInserted()
        {
            var processor = Processor(logs => All(logs, BatchInsertOutcome.Stored));

            var decisions = await processor.ProcessAsync(new[] { Raw("x", "{") });

            Assert.Empty(_inserts);
            Assert.Equal(MessageSettlement.DeadLetter, Assert.Single(decisions).Settlement);
        }

        [Fact]
        public async Task APartialFailure_CompletesWhatWasSaved_AndRetriesOnlyTheRest()
        {
            var processor = Processor(_ => new[] { BatchInsertOutcome.Stored, BatchInsertOutcome.Failed, BatchInsertOutcome.Duplicate });

            var decisions = await processor.ProcessAsync(new[] { Message("m-1"), Message("m-2"), Message("m-3") });

            Assert.Equal(new[] { MessageSettlement.Complete, MessageSettlement.Retry, MessageSettlement.Complete },
                decisions.Select(d => d.Settlement));
        }

        [Fact]
        public async Task WhenTheStoreThrows_ValidMessagesAreRetried_AndBadOnesStillDeadLettered()
        {
            _store.Setup(s => s.InsertAsync(It.IsAny<IReadOnlyList<UserActivityLog>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TimeoutException("MongoDB unreachable"));
            var processor = new ActivityLogBatchProcessor(_store.Object, NullLogger<ActivityLogBatchProcessor>.Instance);

            var decisions = await processor.ProcessAsync(new[] { Message("m-1"), Raw("bad", "{"), Message("m-2") });

            Assert.Equal(new[] { MessageSettlement.Retry, MessageSettlement.DeadLetter, MessageSettlement.Retry },
                decisions.Select(d => d.Settlement));
        }

        // ---------- how the Mongo store tells a duplicate record from a taken id ----------

        [Theory]
        [InlineData("E11000 duplicate key error collection: ListingDB.UserActivityLogs index: _id_ dup key: { _id: 812 }", true)]
        [InlineData("E11000 duplicate key error collection: ListingDB.UserActivityLogs index: ux_MessageId dup key: { MessageId: \"ab12\" }", false)]
        [InlineData(null, false)]
        public void ADuplicateKeyOnTheId_IsAnIdClash_ButOnTheMessageIdIsADuplicateRecord(string? message, bool idClash)
        {
            Assert.Equal(idClash, ActivityLogBatchStoreMongo.IsIdClash(message));
        }
    }
}
