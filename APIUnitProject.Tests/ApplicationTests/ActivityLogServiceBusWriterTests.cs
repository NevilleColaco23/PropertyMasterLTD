using System.Diagnostics;
using System.Text.Json;
using Messaging.Shared;
using Messaging.Shared.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.ActivityLogging;
using PropertyMaster.Infrastructure.Services;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// ActivityLogWriter with Service Bus: sends every field with a MessageId, and never loses a record or fails the
    /// request when sending fails (falls back to a direct MongoDB write with the same MessageId).
    /// </summary>
    [Collection(NotParallelCollection.Name)]   // SendTooSlow_... measures time
    public class ActivityLogServiceBusWriterTests
    {
        private readonly Mock<IUserActivityRepository> _repository = new();
        private readonly Mock<IServiceBusPublisher> _publisher = new();
        private readonly List<(UserActivityEvent Event, string Queue, string MessageId)> _sent = new();

        private ActivityLogWriter Writer(bool serviceBus, double sendTimeoutSeconds = 3)
        {
            _publisher.SetupGet(p => p.IsConfigured).Returns(serviceBus);
            _publisher.Setup(p => p.SendAsync(It.IsAny<UserActivityEvent>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<UserActivityEvent, string, string, CancellationToken>((e, q, id, _) => _sent.Add((e, q, id)))
                .Returns(Task.CompletedTask);

            var options = new ServiceBusOptions { AccessLogQueueName = "activity-log", SendTimeoutSeconds = sendTimeoutSeconds };
            return new ActivityLogWriter(_repository.Object, new HttpContextAccessor(), _publisher.Object,
                Options.Create(options), NullLogger<ActivityLogWriter>.Instance);
        }

        /// <summary>A record with every field set, so a field the message forgets shows up.</summary>
        private static UserActivityLog FullLog() => new()
        {
            UserId = 7,
            Username = "jane",
            ActivityType = ActivityType.Update,
            EntityType = "Booking",
            EntityId = 42,
            Action = "Checked in booking",
            DisplayMessage = "jane checked in booking K3X9 (John Smith, Room 101)",
            Timestamp = new DateTime(2026, 12, 10, 9, 30, 15, DateTimeKind.Utc),
            IPAddress = "203.0.113.5",
            UserAgent = "test-agent",
            SessionId = "session-1",
            IsSuccess = false,
            ErrorMessage = "Room is not clean yet",
            StackTrace = "BookingsController.CheckIn → CheckInBookingCommandHandler.Handle",
            DurationMs = 123,
            Module = "Bookings",
            PropertyId = 12,
            Origin = "Client",
            Metadata = new Dictionary<string, object>
            {
                ["Changes"] = "Status: confirmed → checkedin",
                ["response_Count"] = 3,
                ["BigNumber"] = 5_000_000_000L,
                ["Price"] = 99.5,
                ["Flag"] = true,
                ["Nested"] = new Dictionary<string, object> { ["Room"] = "101", ["Floor"] = 1 },
                ["List"] = new List<object> { "a", 2 }
            }
        };

        [Fact]
        public async Task ServiceBusConfigured_SendsEveryFieldWithAMessageId_AndDoesNotWriteToMongo()
        {
            var writer = Writer(serviceBus: true);
            var log = FullLog();

            await writer.WriteAsync(log);

            var (e, queue, messageId) = Assert.Single(_sent);
            Assert.Equal("activity-log", queue);
            Assert.False(string.IsNullOrWhiteSpace(messageId));
            Assert.Equal(messageId, e.MessageId);
            Assert.Equal(messageId, log.MessageId);

            Assert.Equal(7, e.UserId);
            Assert.Equal("jane", e.Username);
            Assert.Equal((int)ActivityType.Update, e.ActivityType);
            Assert.Equal("Booking", e.EntityType);
            Assert.Equal(42, e.EntityId);
            Assert.Equal("Checked in booking", e.Action);
            Assert.Equal(log.DisplayMessage, e.DisplayMessage);
            Assert.Equal(log.Timestamp, e.Timestamp);
            Assert.Equal("203.0.113.5", e.IPAddress);
            Assert.Equal("test-agent", e.UserAgent);
            Assert.Equal("session-1", e.SessionId);
            Assert.False(e.IsSuccess);
            Assert.Equal("Room is not clean yet", e.ErrorMessage);
            Assert.Equal(log.StackTrace, e.StackTrace);
            Assert.Equal(123, e.DurationMs);
            Assert.Equal("Bookings", e.Module);
            Assert.Equal(12, e.PropertyId);
            Assert.Equal("Client", e.Origin);
            Assert.Equal(log.Metadata!.Keys.OrderBy(k => k), e.Metadata!.Keys.OrderBy(k => k));

            _repository.Verify(r => r.LogActivityAsync(It.IsAny<UserActivityLog>()), Times.Never);
        }

        [Fact]
        public async Task EveryRecordGetsItsOwnMessageId()
        {
            var writer = Writer(serviceBus: true);

            await writer.WriteAsync(FullLog());
            await writer.WriteAsync(FullLog());

            Assert.Equal(2, _sent.Select(s => s.MessageId).Distinct().Count());
        }

        [Fact]
        public async Task ServiceBusNotConfigured_WritesToMongo_WithAMessageId()
        {
            var writer = Writer(serviceBus: false);
            var log = FullLog();

            await writer.WriteAsync(log);

            _repository.Verify(r => r.LogActivityAsync(log), Times.Once);
            Assert.False(string.IsNullOrWhiteSpace(log.MessageId));
            Assert.Equal(ActivityLogSource.Direct, log.Source);
            _publisher.Verify(p => p.SendAsync(It.IsAny<UserActivityEvent>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Source_IsSetByTheWriter_NotTakenFromTheCaller()
        {
            var writer = Writer(serviceBus: false);
            var log = FullLog();
            log.Source = ActivityLogSource.ServiceBus;   // a caller can't claim a path the record didn't take

            await writer.WriteAsync(log);

            Assert.Equal(ActivityLogSource.Direct, log.Source);
        }

        [Fact]
        public async Task SentToServiceBus_IsNotMarkedAsDirect()
        {
            var writer = Writer(serviceBus: true);
            var log = FullLog();

            await writer.WriteAsync(log);

            Assert.Single(_sent);
            Assert.Null(log.Source);   // AccessLogFunction sets "ServiceBus" when it saves the record
            _repository.Verify(r => r.LogActivityAsync(It.IsAny<UserActivityLog>()), Times.Never);
        }

        [Fact]
        public async Task SendFails_FallsBackToMongo_WithTheSameMessageId()
        {
            var writer = Writer(serviceBus: true);
            string? sentId = null;
            _publisher.Setup(p => p.SendAsync(It.IsAny<UserActivityEvent>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<UserActivityEvent, string, string, CancellationToken>((_, _, id, _) => sentId = id)
                .ThrowsAsync(new InvalidOperationException("namespace unreachable"));
            var log = FullLog();

            await writer.WriteAsync(log);

            _repository.Verify(r => r.LogActivityAsync(log), Times.Once);
            Assert.NotNull(sentId);
            Assert.Equal(sentId, log.MessageId);   // so a send that did in fact arrive is still one record
            Assert.Equal(ActivityLogSource.DirectFallback, log.Source);
        }

        [Fact]
        public async Task SendTooSlow_TimesOut_AndFallsBackToMongo()
        {
            var writer = Writer(serviceBus: true, sendTimeoutSeconds: 0.2);
            _publisher.Setup(p => p.SendAsync(It.IsAny<UserActivityEvent>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns<UserActivityEvent, string, string, CancellationToken>((_, _, _, ct) => Task.Delay(Timeout.Infinite, ct));
            var log = FullLog();

            var elapsed = Stopwatch.StartNew();
            await writer.WriteAsync(log);

            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5));
            _repository.Verify(r => r.LogActivityAsync(log), Times.Once);
            Assert.Equal(ActivityLogSource.DirectFallback, log.Source);
        }

        [Fact]
        public async Task SendAndFallbackBothFail_DoesNotThrow()
        {
            var writer = Writer(serviceBus: true);
            _publisher.Setup(p => p.SendAsync(It.IsAny<UserActivityEvent>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("namespace unreachable"));
            _repository.Setup(r => r.LogActivityAsync(It.IsAny<UserActivityLog>())).ThrowsAsync(new TimeoutException("mongo down"));

            await writer.WriteAsync(FullLog());   // the request being logged must not fail
        }

        // ---------- the message itself ----------

        [Fact]
        public void Message_RoundTrip_KeepsEveryFieldAndTheMetadataTypes()
        {
            var log = FullLog();
            log.MessageId = "m-1";
            var body = BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(ActivityLogMessage.ToEvent(log), MessagingJson.Options));

            var read = ActivityLogMessage.TryRead(body, "m-1", out var problem);

            Assert.Null(problem);
            Assert.NotNull(read);
            Assert.Equal("m-1", read!.MessageId);
            Assert.Equal(0, read.Id);   // the receiver takes the id from the counter
            foreach (var p in typeof(UserActivityLog).GetProperties().Where(p => p.Name is not ("Id" or "Metadata" or "Source")))
                Assert.Equal(p.GetValue(log), p.GetValue(read));
            Assert.Equal(ActivityLogSource.ServiceBus, read.Source);   // set by the receiver, not carried in the message
            Assert.Equal(DateTimeKind.Utc, read.Timestamp.Kind);

            var m = read.Metadata!;
            Assert.Equal("Status: confirmed → checkedin", m["Changes"]);
            Assert.Equal(3, m["response_Count"]);
            Assert.Equal(5_000_000_000L, m["BigNumber"]);
            Assert.Equal(99.5, m["Price"]);
            Assert.Equal(true, m["Flag"]);
            var nested = Assert.IsType<Dictionary<string, object?>>(m["Nested"]);
            Assert.Equal("101", nested["Room"]);
            Assert.Equal(1, nested["Floor"]);
            Assert.Equal(new List<object?> { "a", 2 }, Assert.IsType<List<object?>>(m["List"]));
        }
    }
}
