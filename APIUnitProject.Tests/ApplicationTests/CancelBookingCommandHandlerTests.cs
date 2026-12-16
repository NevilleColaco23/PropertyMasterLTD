using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.Application.Bookings.Queries;
using PropertyMaster.Application.Bookings.Services;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.Email;
using Xunit;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>Cancelling a booking emails the guest through the outbox.</summary>
    public class CancelBookingCommandHandlerTests
    {
        private const int DemoPropertyId = -1;
        private const string BookingId = "BK00000001";

        private readonly Mock<IEmailQueueService> _emails = new();
        private readonly BookingActivityLoggingTests.FakeMongo _mongo = new();

        private async Task<BookingEntity> Cancel(int propertyId, string guestEmail)
        {
            _mongo.Bookings.Enqueue(new BookingEntity { BookingId = BookingId, PropertyId = propertyId, RoomNumber = "101", Status = "confirmed" });

            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.Is<GetBookingForEditQuery>(q => q.BookingId == BookingId), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BookingEditResponse { BookingId = BookingId, Guest = new BookingEditGuest { Email = guestEmail } });
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:DemoPropertyId"] = DemoPropertyId.ToString() })
                .Build();
            var notifier = new BookingCancellationNotifier(mediator.Object, _emails.Object, configuration, NullLogger<BookingCancellationNotifier>.Instance);

            var handler = new CancelBookingCommandHandler(Mock.Of<IBookingsRepository>(), _mongo.Database,
                new BookingActivityLogger(_mongo.Database, Mock.Of<IActivityLogWriter>()), notifier);
            return await handler.Handle(new CancelBookingCommand(BookingId, 7), CancellationToken.None);
        }

        private void AssertNothingQueued() =>
            _emails.Verify(e => e.QueueEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);

        [Fact]
        public async Task GuestWithEmail_QueuesOneEmail()
        {
            await Cancel(12, "guest@example.com");

            _emails.Verify(e => e.QueueEmailAsync("guest@example.com", $"Your booking {BookingId} has been cancelled",
                It.Is<string>(html => html.Contains(BookingId)), "booking"), Times.Once);
            _emails.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task GuestWithoutEmail_QueuesNothing()
        {
            await Cancel(12, "");

            AssertNothingQueued();
        }

        [Fact]
        public async Task DemoProperty_QueuesNothing()
        {
            await Cancel(DemoPropertyId, "guest@example.com");

            AssertNothingQueued();
        }

        [Fact]
        public async Task FailingEmailQueue_DoesNotFailTheCancellation()
        {
            _emails.Setup(e => e.QueueEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ThrowsAsync(new TimeoutException("database unreachable"));

            var booking = await Cancel(12, "guest@example.com");

            Assert.Equal("cancelled", booking.Status);
        }
    }
}
