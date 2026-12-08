using MediatR;
using MongoDB.Driver;
using PropertyMaster.Application.RoomBlocks;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Bookings.Services;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// Handler for updating booking check-in and check-out dates
    /// </summary>
    public class UpdateBookingDatesCommandHandler : IRequestHandler<UpdateBookingDatesCommand, BookingEntity>
    {
        private readonly IBookingsRepository _bookingsRepository;
        private readonly IMongoDatabase _database;
        private readonly BookingActivityLogger _activityLogger;

        public UpdateBookingDatesCommandHandler(
            IBookingsRepository bookingsRepository,
            IMongoDatabase database,
            BookingActivityLogger activityLogger)
        {
            _bookingsRepository = bookingsRepository;
            _database = database;
            _activityLogger = activityLogger;
        }

        public async Task<BookingEntity> Handle(UpdateBookingDatesCommand request, CancellationToken cancellationToken)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            int? propertyId = null; // known once the booking is loaded, for the failure log
            try
            {

                // 1. Validate dates
                if (request.NewCheckInDate >= request.NewCheckOutDate)
                {
                    throw new InvalidOperationException("Check-in date must be before check-out date");
                }

                // 2. Get the booking (query with projection to avoid _id deserialization issues)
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

                // 3. Check for conflicts with other bookings in the same room
                var conflictFilter = Builders<BookingEntity>.Filter.And(
                    Builders<BookingEntity>.Filter.Eq(b => b.PropertyId, booking.PropertyId), // same room of the same property
                    Builders<BookingEntity>.Filter.Eq(b => b.RoomNumber, booking.RoomNumber),
                    Builders<BookingEntity>.Filter.Ne(b => b.BookingId, request.BookingId), // Exclude current booking
                    Builders<BookingEntity>.Filter.Ne(b => b.Status, "cancelled"), // cancelled bookings don't block the room
                    Builders<BookingEntity>.Filter.Or(
                        // New dates overlap with existing booking
                        Builders<BookingEntity>.Filter.And(
                            Builders<BookingEntity>.Filter.Lte(b => b.CheckInDate, request.NewCheckOutDate),
                            Builders<BookingEntity>.Filter.Gte(b => b.CheckOutDate, request.NewCheckInDate)
                        )
                    )
                );

                var conflictingBooking = await bookingsCollection.Find(conflictFilter).FirstOrDefaultAsync(cancellationToken);

                if (conflictingBooking != null)
                {
                    throw new InvalidOperationException($"The new dates conflict with another booking (ID: {conflictingBooking.BookingId})");
                }

                var block = await RoomBlockAvailability.FindOverlappingBlockAsync(
                    _database, booking.PropertyId, booking.RoomNumber, request.NewCheckInDate, request.NewCheckOutDate, cancellationToken);
                if (block != null)
                {
                    throw new InvalidOperationException($"Room '{booking.RoomNumber}' is {RoomBlockAvailability.Describe(block)} for the new dates");
                }

                // 4. Calculate new price based on new duration (optional - implement if price calculation logic exists)
                var oldCheckInDate = booking.CheckInDate;
                var oldCheckOutDate = booking.CheckOutDate;
                var oldTotalPrice = booking.TotalPrice;
                var oldDuration = (booking.CheckOutDate - booking.CheckInDate).Days;
                var newDuration = (request.NewCheckOutDate - request.NewCheckInDate).Days;
                var pricePerNight = booking.TotalPrice / oldDuration;
                var newTotalPrice = pricePerNight * newDuration;

                // 5. Update the booking
                var who = await BookingLog.UserLabelAsync(_database, request.UserId, cancellationToken);
                var update = Builders<BookingEntity>.Update
                    .Set(b => b.CheckInDate, request.NewCheckInDate)
                    .Set(b => b.CheckOutDate, request.NewCheckOutDate)
                    .Set(b => b.TotalPrice, newTotalPrice)
                    .Push(b => b.Log, BookingLog.Entry("Dates changed", who,
                        BookingChanges.Describe(
                            new Dictionary<string, object?>
                            {
                                ["checkInDate"] = oldCheckInDate, ["checkOutDate"] = oldCheckOutDate, ["totalPrice"] = oldTotalPrice
                            },
                            new Dictionary<string, object?>
                            {
                                ["checkInDate"] = request.NewCheckInDate, ["checkOutDate"] = request.NewCheckOutDate, ["totalPrice"] = newTotalPrice
                            })))
                    .Set(b => b.LastModified, DateTime.UtcNow);

                var updateResult = await bookingsCollection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken);

                if (updateResult.ModifiedCount == 0)
                {
                    throw new InvalidOperationException("Failed to update booking dates");
                }

                // Update local object
                booking.CheckInDate = request.NewCheckInDate;
                booking.CheckOutDate = request.NewCheckOutDate;
                booking.TotalPrice = newTotalPrice;
                booking.LastModified = DateTime.UtcNow;

                // Log activity
                await _activityLogger.LogBookingDateUpdate(
                    bookingId: request.BookingId,
                    oldCheckIn: oldCheckInDate,
                    oldCheckOut: oldCheckOutDate,
                    newCheckIn: request.NewCheckInDate,
                    newCheckOut: request.NewCheckOutDate,
                    oldPrice: (decimal)oldTotalPrice,
                    newPrice: (decimal)newTotalPrice,
                    userId: request.UserId,
                    propertyId: booking.PropertyId,
                    durationMs: stopwatch.ElapsedMilliseconds,
                    isSuccess: true
                );

                return booking;
            }
            catch (Exception ex)
            {
                // Log failed operation
                await _activityLogger.LogFailedOperation(
                    operationType: "BookingDateUpdate",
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
