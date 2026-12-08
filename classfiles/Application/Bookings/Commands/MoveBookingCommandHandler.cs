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
    /// Handler for moving a booking to a different room
    /// </summary>
    public class MoveBookingCommandHandler : IRequestHandler<MoveBookingCommand, BookingEntity>
    {
        private readonly IBookingsRepository _bookingsRepository;
        private readonly IMongoDatabase _database;
        private readonly BookingActivityLogger _activityLogger;

        public MoveBookingCommandHandler(
            IBookingsRepository bookingsRepository,
            IMongoDatabase database,
            BookingActivityLogger activityLogger)
        {
            _bookingsRepository = bookingsRepository;
            _database = database;
            _activityLogger = activityLogger;
        }

        public async Task<BookingEntity> Handle(MoveBookingCommand request, CancellationToken cancellationToken)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            int? propertyId = null; // known once the booking is loaded, for the failure log
            try
            {

                // 1. Get the booking (query as BsonDocument to avoid _id deserialization issues)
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

                // 2. Validate new room exists in the booking's property and is available
                var roomsCollection = _database.GetCollection<MongoDB.Bson.BsonDocument>(MongoCollections.RoomCollection);
                var roomFilter = RoomOfProperty.Filter(booking.PropertyId, request.NewRoomNumber);
                var room = await roomsCollection.Find(roomFilter).FirstOrDefaultAsync(cancellationToken);

                if (room == null)
                {
                    throw new InvalidOperationException($"Room '{request.NewRoomNumber}' not found");
                }

                // 3. Check if target room is available for the booking dates
                var conflictFilter = Builders<BookingEntity>.Filter.And(
                    Builders<BookingEntity>.Filter.Eq(b => b.PropertyId, booking.PropertyId), // same room of the same property
                    Builders<BookingEntity>.Filter.Eq(b => b.RoomNumber, request.NewRoomNumber),
                    Builders<BookingEntity>.Filter.Ne(b => b.BookingId, request.BookingId), // Exclude current booking
                    Builders<BookingEntity>.Filter.Ne(b => b.Status, "cancelled"), // cancelled bookings don't block the room
                    Builders<BookingEntity>.Filter.Or(
                        // Booking overlaps with existing booking
                        Builders<BookingEntity>.Filter.And(
                            Builders<BookingEntity>.Filter.Lte(b => b.CheckInDate, booking.CheckOutDate),
                            Builders<BookingEntity>.Filter.Gte(b => b.CheckOutDate, booking.CheckInDate)
                        )
                    )
                );

                var conflictingBooking = await bookingsCollection.Find(conflictFilter).FirstOrDefaultAsync(cancellationToken);

                if (conflictingBooking != null)
                {
                    throw new InvalidOperationException($"Room '{request.NewRoomNumber}' is not available for the booking dates");
                }

                var block = await RoomBlockAvailability.FindOverlappingBlockAsync(
                    _database, booking.PropertyId, request.NewRoomNumber, booking.CheckInDate, booking.CheckOutDate, cancellationToken);
                if (block != null)
                {
                    throw new InvalidOperationException($"Room '{request.NewRoomNumber}' is {RoomBlockAvailability.Describe(block)} for the booking dates");
                }

                // 4. Update the booking
                var oldRoomNumber = booking.RoomNumber;
                booking.RoomNumber = request.NewRoomNumber;
                booking.LastModified = DateTime.UtcNow;

                var who = await BookingLog.UserLabelAsync(_database, request.UserId, cancellationToken);
                var update = Builders<BookingEntity>.Update
                    .Set(b => b.RoomNumber, request.NewRoomNumber)
                    .Push(b => b.Log, BookingLog.Entry("Moved to another room", who,
                        BookingChanges.Describe(
                            new Dictionary<string, object?> { ["roomNumber"] = oldRoomNumber },
                            new Dictionary<string, object?> { ["roomNumber"] = request.NewRoomNumber })))
                    .Set(b => b.LastModified, DateTime.UtcNow);

                var updateResult = await bookingsCollection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken);

                if (updateResult.ModifiedCount == 0)
                {
                    throw new InvalidOperationException("Failed to update booking");
                }

                // Log activity
                await _activityLogger.LogBookingMove(
                    bookingId: request.BookingId,
                    oldRoomNumber: oldRoomNumber,
                    newRoomNumber: request.NewRoomNumber,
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
                    operationType: "BookingMove",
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
