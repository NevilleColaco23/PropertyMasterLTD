using MediatR;
using MongoDB.Driver;
using PropertyMaster.Domain.Bookings;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Bookings.Services;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// Handler for canceling a booking
    /// </summary>
    public class CancelBookingCommandHandler : IRequestHandler<CancelBookingCommand, BookingEntity>
    {
        private readonly IBookingsRepository _bookingsRepository;
        private readonly IMongoDatabase _database;
        private readonly BookingActivityLogger _activityLogger;
        private readonly IBookingCancellationNotifier _notifier;

        public CancelBookingCommandHandler(
            IBookingsRepository bookingsRepository,
            IMongoDatabase database,
            BookingActivityLogger activityLogger,
            IBookingCancellationNotifier notifier)
        {
            _bookingsRepository = bookingsRepository;
            _database = database;
            _activityLogger = activityLogger;
            _notifier = notifier;
        }

        public async Task<BookingEntity> Handle(CancelBookingCommand request, CancellationToken cancellationToken)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            int? propertyId = null; // known once the booking is loaded, for the failure log
            try
            {

                // 1. Get the booking (query with projection to avoid _id deserialization issues)
                var bookingsCollection = _database.GetCollection<BookingEntity>(MongoCollections.BookingsCollection);
                var filter = Builders<BookingEntity>.Filter.Eq(b => b.BookingId, request.BookingId);

                // Project to exclude _id field from deserialization
                var projection = Builders<BookingEntity>.Projection.Exclude("_id");
                var booking = await bookingsCollection.Find(filter)
                    .Project<BookingEntity>(projection)
                    .FirstOrDefaultAsync(cancellationToken);

                if (booking == null)
                {
                    throw new InvalidOperationException($"Booking with ID '{request.BookingId}' not found");
                }
                propertyId = booking.PropertyId;

                // 2. Check if already cancelled
                if (string.Equals(booking.Status, BookingStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Booking '{request.BookingId}' is already cancelled");
                }

                if (string.Equals(booking.Status, BookingStatuses.CheckedIn, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Booking '{request.BookingId}' is already checked in and can't be cancelled");
                }
                if (string.Equals(booking.Status, BookingStatuses.CheckedOut, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Booking '{request.BookingId}' is already checked out and can't be cancelled");
                }

                // 3. Mark the booking cancelled. IsConfirmed is left as it was; the lifecycle lives in Status.
                var cancelledAt = DateTime.UtcNow;
                var reason = string.IsNullOrWhiteSpace(request.CancellationReason) ? null : request.CancellationReason.Trim();
                var who = await BookingLog.UserLabelAsync(_database, request.UserId, cancellationToken);
                var update = Builders<BookingEntity>.Update
                    .Set(b => b.Status, BookingStatuses.Cancelled)
                    .Set(b => b.StatusId, BookingStatuses.CancelledId)
                    .Set(b => b.CancelledAt, cancelledAt)
                    .Set(b => b.CancelledBy, request.UserId)
                    .Set(b => b.CancellationReason, reason)
                    .Push(b => b.Log, BookingLog.Entry("Booking cancelled", who, BookingChanges.Describe(
                        new Dictionary<string, object?> { ["status"] = booking.Status, ["cancellationReason"] = booking.CancellationReason },
                        new Dictionary<string, object?> { ["status"] = BookingStatuses.Cancelled, ["cancellationReason"] = reason })))
                    .Set(b => b.LastModified, cancelledAt);

                var updateResult = await bookingsCollection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken);

                if (updateResult.ModifiedCount == 0)
                {
                    throw new InvalidOperationException("Failed to cancel booking");
                }

                // Update local object
                booking.Status = BookingStatuses.Cancelled;
                booking.StatusId = BookingStatuses.CancelledId;
                booking.CancelledAt = cancelledAt;
                booking.CancelledBy = request.UserId;
                booking.CancellationReason = reason;
                booking.LastModified = cancelledAt;

                // Log activity
                await _activityLogger.LogBookingCancellation(
                    bookingId: request.BookingId,
                    roomNumber: booking.RoomNumber,
                    checkInDate: booking.CheckInDate,
                    checkOutDate: booking.CheckOutDate,
                    cancellationReason: request.CancellationReason,
                    userId: request.UserId,
                    propertyId: booking.PropertyId,
                    durationMs: stopwatch.ElapsedMilliseconds,
                    isSuccess: true
                );

                await _notifier.NotifyGuestAsync(request.BookingId, booking.PropertyId);

                return booking;
            }
            catch (Exception ex)
            {
                // Log failed operation
                await _activityLogger.LogFailedOperation(
                    operationType: "BookingCancellation",
                    bookingId: request.BookingId,
                    errorMessage: ex.Message,
                    stackTrace: ex.StackTrace,
                    userId: request.UserId,
                    propertyId: propertyId,
                    durationMs: stopwatch.ElapsedMilliseconds
                );

                throw;
            }
        }
    }
}
