using MediatR;
using MongoDB.Driver;
using PropertyMaster.Application.RoomBlocks;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Services;
using PropertyMaster.Application.Bookings.Services;
using BookingEntity = PropertyMaster.Domain.Bookings.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// Handler for creating a new booking
    /// </summary>
    public class CreateBookingCommandHandler : IRequestHandler<CreateBookingCommand, BookingEntity>
    {
        private const string BookingIdChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

        private readonly IMongoDatabase _database;
        private readonly ICounterService _counterService;
        private readonly BookingActivityLogger _activityLogger;

        public CreateBookingCommandHandler(
            IMongoDatabase database,
            ICounterService counterService,
            BookingActivityLogger activityLogger)
        {
            _database = database;
            _counterService = counterService;
            _activityLogger = activityLogger;
        }

        public async Task<BookingEntity> Handle(CreateBookingCommand request, CancellationToken cancellationToken)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (request.CheckOutDate <= request.CheckInDate)
                {
                    throw new InvalidOperationException("Check-out date must be after check-in date");
                }

                var bookingsCollection = _database.GetCollection<BookingEntity>(MongoCollections.BookingsCollection);

                // Validate the room exists in the booking's property (room codes like "101" repeat across properties)
                var roomsCollection = _database.GetCollection<MongoDB.Bson.BsonDocument>(MongoCollections.RoomCollection);
                var roomFilter = RoomOfProperty.Filter(request.PropertyId, request.RoomNumber);
                var room = await roomsCollection.Find(roomFilter).FirstOrDefaultAsync(cancellationToken);

                if (room == null)
                {
                    throw new InvalidOperationException($"Room '{request.RoomNumber}' not found");
                }

                // Every guest belongs to one property: a booking can only be made for a guest of its own property
                var guest = await _database.GetCollection<MongoDB.Bson.BsonDocument>(MongoCollections.GuestsCollection)
                    .Find(Builders<MongoDB.Bson.BsonDocument>.Filter.Eq("guestId", MongoDB.Bson.BsonValue.Create(request.GuestId)))
                    .FirstOrDefaultAsync(cancellationToken);
                if (guest == null || !PropertyMaster.Application.Guests.GuestScope.BelongsTo(guest, new[] { request.PropertyId }))
                {
                    throw new InvalidOperationException("Guest not found for this property");
                }

                // Check for overlapping bookings on the same room
                var conflictFilter = Builders<BookingEntity>.Filter.And(
                    Builders<BookingEntity>.Filter.Eq(b => b.PropertyId, request.PropertyId), // same room of the same property
                    Builders<BookingEntity>.Filter.Eq(b => b.RoomNumber, request.RoomNumber),
                    Builders<BookingEntity>.Filter.Ne(b => b.Status, "cancelled"), // cancelled bookings don't block the room
                    Builders<BookingEntity>.Filter.Lt(b => b.CheckInDate, request.CheckOutDate),
                    Builders<BookingEntity>.Filter.Gt(b => b.CheckOutDate, request.CheckInDate)
                );

                var conflictingBooking = await bookingsCollection.Find(conflictFilter).FirstOrDefaultAsync(cancellationToken);
                if (conflictingBooking != null)
                {
                    throw new InvalidOperationException($"Room '{request.RoomNumber}' is not available for the selected dates");
                }

                var block = await RoomBlockAvailability.FindOverlappingBlockAsync(
                    _database, request.PropertyId, request.RoomNumber, request.CheckInDate, request.CheckOutDate, cancellationToken);
                if (block != null)
                {
                    throw new InvalidOperationException($"Room '{request.RoomNumber}' is {RoomBlockAvailability.Describe(block)} for the selected dates");
                }

                var who = await BookingLog.UserLabelAsync(_database, request.UserId, cancellationToken);
                var nextId = await _counterService.GetNextSequenceValue(nameof(BookingEntity));

                var booking = new BookingEntity
                {
                    Id = nextId,
                    BookingId = GenerateBookingId(),
                    PropertyId = request.PropertyId,
                    GuestId = request.GuestId,
                    StaffId = request.UserId,
                    RoomNumber = request.RoomNumber,
                    BookingDate = DateTime.UtcNow,
                    CheckInDate = request.CheckInDate,
                    CheckOutDate = request.CheckOutDate,
                    NumberOfGuests = request.NumberOfGuests,
                    Adults = request.Adults,
                    Children = request.Children,
                    Nights = (int)(request.CheckOutDate.Date - request.CheckInDate.Date).TotalDays,
                    Remarks = string.IsNullOrWhiteSpace(request.Remarks) ? null : request.Remarks.Trim(),
                    RoomPreferences = string.IsNullOrWhiteSpace(request.RoomPreferences) ? null : request.RoomPreferences.Trim(),
                    TaxAmount = request.TaxAmount,
                    Currency = string.IsNullOrWhiteSpace(request.Currency) ? null : request.Currency.Trim().ToUpperInvariant(),
                    TotalPrice = request.TotalPrice,
                    PaymentStatusId = request.PaymentStatusId,
                    BookingSourceId = request.BookingSourceId,
                    SpecialRequests = string.IsNullOrWhiteSpace(request.SpecialRequests)
                        ? new List<string>()
                        : new List<string> { request.SpecialRequests },
                    IsConfirmed = request.IsConfirmed,
                    Log = new List<string>
                    {
                        BookingLog.Entry(request.IsConfirmed ? "Booking created" : "Booking created (unconfirmed)", who,
                            $"room {request.RoomNumber}, {request.CheckInDate:d MMM yyyy} to {request.CheckOutDate:d MMM yyyy}")
                    },
                    LastModified = DateTime.UtcNow
                };

                await bookingsCollection.InsertOneAsync(booking, cancellationToken: cancellationToken);

                await SaveGuestDetailsAsync(request, cancellationToken);

                await _activityLogger.LogBookingCreation(
                    bookingId: booking.BookingId,
                    roomNumber: booking.RoomNumber,
                    checkInDate: booking.CheckInDate,
                    checkOutDate: booking.CheckOutDate,
                    userId: request.UserId,
                    propertyId: booking.PropertyId,
                    durationMs: stopwatch.ElapsedMilliseconds,
                    isSuccess: true
                );

                return booking;
            }
            catch (Exception ex)
            {
                await _activityLogger.LogFailedOperation(
                    operationType: "BookingCreate",
                    bookingId: string.Empty,
                    errorMessage: ex.Message,
                    stackTrace: ex.StackTrace,
                    userId: request.UserId,
                    propertyId: request.PropertyId,
                    durationMs: stopwatch.ElapsedMilliseconds
                );

                throw;
            }
        }

        /// <summary>
        /// Writes the contact/profile details entered on the booking onto the guest record. Blank values never
        /// erase what is already stored.
        /// </summary>
        private async Task SaveGuestDetailsAsync(CreateBookingCommand request, CancellationToken ct)
        {
            var g = request.Guest;
            if (g == null) return;

            var u = Builders<MongoDB.Bson.BsonDocument>.Update;
            var update = new List<UpdateDefinition<MongoDB.Bson.BsonDocument>>();
            void SetText(string field, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value)) update.Add(u.Set(field, value.Trim()));
            }
            SetText("email", g.Email);
            SetText("phoneNumber", g.PhoneNumber);
            SetText("nationality", g.Nationality);
            SetText("placeOfBirth", g.PlaceOfBirth);
            SetText("address", g.Address);
            if (g.DateOfBirth.HasValue)
                update.Add(u.Set("dateOfBirth", DateTime.SpecifyKind(g.DateOfBirth.Value.Date, DateTimeKind.Utc)));
            if (update.Count == 0) return;

            update.Add(u.Set("lastModified", DateTime.UtcNow));
            var guests = _database.GetCollection<MongoDB.Bson.BsonDocument>("Guests");
            await guests.UpdateOneAsync(
                Builders<MongoDB.Bson.BsonDocument>.Filter.Eq("guestId", MongoDB.Bson.BsonValue.Create(request.GuestId)),
                u.Combine(update), cancellationToken: ct);
        }

        private static string GenerateBookingId()
        {
            var random = Random.Shared;
            var chars = new char[10];
            for (int i = 0; i < chars.Length; i++)
            {
                chars[i] = BookingIdChars[random.Next(BookingIdChars.Length)];
            }
            return new string(chars);
        }
    }
}
