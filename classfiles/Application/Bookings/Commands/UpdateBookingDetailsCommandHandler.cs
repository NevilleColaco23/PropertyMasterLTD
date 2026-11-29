using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using MyWarehouse.Application.Bookings;
using MyWarehouse.Application.Dependencies.Services;

namespace MyWarehouse.Application.Bookings.Commands
{
    /// <summary>
    /// Saves the details staff add to a quick booking and (optionally) confirms it.
    /// Works on BsonDocument so it also handles bookings whose _id is not a long (e.g. seeded data).
    /// </summary>
    public class UpdateBookingDetailsCommandHandler : IRequestHandler<UpdateBookingDetailsCommand, bool>
    {
        private const string GuestsCollection = "Guests";

        private readonly IMongoDatabase _database;

        private readonly ICurrentUserService _currentUser;

        public UpdateBookingDetailsCommandHandler(IMongoDatabase database, ICurrentUserService currentUser)
        {
            _database = database;
            _currentUser = currentUser;
        }

        public async Task<bool> Handle(UpdateBookingDetailsCommand request, CancellationToken cancellationToken)
        {
            var d = request.Details;
            var guest = d.Guest;

            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
            var bookingFilter = Builders<BsonDocument>.Filter.Eq("bookingId", request.BookingId);
            var booking = await bookings.Find(bookingFilter).FirstOrDefaultAsync(cancellationToken);
            if (booking == null)
                throw new InvalidOperationException($"Booking '{request.BookingId}' not found");

            if (string.IsNullOrWhiteSpace(guest.FirstName))
                throw new InvalidOperationException("Guest name is required");

            // Confirming needs the "real" data a quick booking is missing
            if (d.IsConfirmed)
            {
                if (d.TotalPrice <= 0)
                    throw new InvalidOperationException("Enter the total price to confirm the booking");
                if (string.IsNullOrWhiteSpace(guest.PhoneNumber) && string.IsNullOrWhiteSpace(guest.Email))
                    throw new InvalidOperationException("Add a phone number or email for the guest to confirm the booking");
                if (d.PaymentStatusId == 0)
                    throw new InvalidOperationException("Select a payment status to confirm the booking");
                if (d.BookingSourceId == 0)
                    throw new InvalidOperationException("Select a booking source to confirm the booking");
            }

            var who = await BookingLog.UserLabelAsync(_database, _currentUser.UserId, cancellationToken);
            var now = DateTime.UtcNow;

            var bookingUpdate = Builders<BsonDocument>.Update
                .Set("numberOfGuests", d.NumberOfGuests)
                .Set("totalPrice", d.TotalPrice)
                .Set("paymentStatusId", d.PaymentStatusId)
                .Set("bookingSourceId", d.BookingSourceId)
                .Set("specialRequests", string.IsNullOrWhiteSpace(d.SpecialRequests)
                    ? new BsonArray()
                    : new BsonArray { d.SpecialRequests.Trim() })
                .Set("isConfirmed", d.IsConfirmed)
                .Push(BookingLog.Field, BookingLog.Entry(
                    d.IsConfirmed ? "Booking confirmed" : "Details saved", who))
                .Set("lastModified", now);
            await bookings.UpdateOneAsync(bookingFilter, bookingUpdate, cancellationToken: cancellationToken);

            if (booking.TryGetValue("guestId", out var guestIdValue) && guestIdValue.IsNumeric)
            {
                var guests = _database.GetCollection<BsonDocument>(GuestsCollection);
                var guestFilter = Builders<BsonDocument>.Filter.Eq("guestId", BsonValue.Create(guestIdValue.ToInt64()));
                var guestUpdate = Builders<BsonDocument>.Update
                    .Set("firstName", guest.FirstName.Trim())
                    .Set("lastName", (guest.LastName ?? string.Empty).Trim())
                    .Set("email", (guest.Email ?? string.Empty).Trim())
                    .Set("phoneNumber", (guest.PhoneNumber ?? string.Empty).Trim())
                    .Set("nationality", (guest.Nationality ?? string.Empty).Trim())
                    .Set("needsDetails", !d.IsConfirmed)
                    .Set("lastModified", now);
                await guests.UpdateOneAsync(guestFilter, guestUpdate, cancellationToken: cancellationToken);
            }

            return true;
        }
    }
}
