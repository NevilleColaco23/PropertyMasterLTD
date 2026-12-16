using MediatR;
using PropertyMaster.Application.Bookings.Queries;
using PropertyMaster.Application.Bookings.Services;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.WebApi.API.V1;

namespace PropertyMaster.WebApi.Email
{
    /// <summary>Queues the cancellation email in the outbox, if the guest has an email address.</summary>
    public class BookingCancellationNotifier : IBookingCancellationNotifier
    {
        private readonly IMediator _mediator;
        private readonly IEmailQueueService _emailQueue;
        private readonly ILogger<BookingCancellationNotifier> _logger;
        private readonly int _demoPropertyId;

        public BookingCancellationNotifier(
            IMediator mediator,
            IEmailQueueService emailQueue,
            IConfiguration configuration,
            ILogger<BookingCancellationNotifier> logger)
        {
            _mediator = mediator;
            _emailQueue = emailQueue;
            _logger = logger;
            _demoPropertyId = DemoGuest.DemoPropertyId(configuration);
        }

        public async Task NotifyGuestAsync(string bookingId, int propertyId)
        {
            // The guest demo is public: it must never send email to addresses typed into it
            if (propertyId == _demoPropertyId) return;

            try
            {
                var booking = await _mediator.Send(new GetBookingForEditQuery(bookingId));
                if (booking == null || string.IsNullOrWhiteSpace(booking.Guest.Email)) return;

                await _emailQueue.QueueEmailAsync(booking.Guest.Email, BookingCancellationEmail.Subject(booking), BookingCancellationEmail.Build(booking), "booking");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not queue the cancellation email for booking {BookingId}", bookingId);
            }
        }
    }
}
