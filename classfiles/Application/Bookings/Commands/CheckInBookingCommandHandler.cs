using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using MyWarehouse.Domain.Bookings;

namespace MyWarehouse.Application.Bookings.Commands
{
    /// <summary>
    /// Checks a guest in: saves the guest's details and ID, confirms the booking, records any payment taken,
    /// and sets status "checkedin" with who and when.
    /// Works on BsonDocument so it also handles bookings whose _id is not a long (e.g. seeded data).
    /// </summary>
    public class CheckInBookingCommandHandler : IRequestHandler<CheckInBookingCommand, bool>
    {
        private const string GuestsCollection = "Guests";

        private readonly IMongoDatabase _database;

        public CheckInBookingCommandHandler(IMongoDatabase database) => _database = database;

        public async Task<bool> Handle(CheckInBookingCommand request, CancellationToken cancellationToken)
        {
            var r = request.Request;
            var f = Builders<BsonDocument>.Filter;

            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
            var booking = await bookings.Find(f.Eq("bookingId", request.BookingId)).FirstOrDefaultAsync(cancellationToken);
            if (booking == null)
                throw new InvalidOperationException($"Booking '{request.BookingId}' not found");

            var status = booking.TryGetValue("status", out var s) && s.IsString ? s.AsString : null;
            var checkIn = booking.GetValue("checkInDate", DateTime.MinValue).ToUniversalTime();
            var checkOut = booking.GetValue("checkOutDate", DateTime.MinValue).ToUniversalTime();
            var today = (r.LocalDate ?? DateTime.UtcNow).Date;

            CheckInRules.Validate(status, checkIn, checkOut, today, r);

            var now = DateTime.UtcNow;
            var update = Builders<BsonDocument>.Update
                .Set("numberOfGuests", r.NumberOfGuests)
                .Set("totalPrice", r.TotalPrice)
                .Set("paymentStatusId", r.PaymentStatusId)
                .Set("bookingSourceId", r.BookingSourceId)
                .Set("specialRequests", string.IsNullOrWhiteSpace(r.SpecialRequests)
                    ? new BsonArray()
                    : new BsonArray { r.SpecialRequests.Trim() })
                .Set("isConfirmed", true)
                .Set("status", BookingStatuses.CheckedIn)
                .Set("checkedInAt", now)
                .Set("checkedInBy", r.UserId)
                .Set("lastModified", now);

            if (r.AmountPaid is > 0)
            {
                update = update.Set("amountPaid", r.AmountPaid.Value);
                if (!string.IsNullOrWhiteSpace(r.PaymentMethod))
                    update = update.Set("paymentMethod", r.PaymentMethod.Trim());
            }

            // Only if nobody checked in or cancelled it since we read it
            var result = await bookings.UpdateOneAsync(
                f.And(f.Eq("bookingId", request.BookingId),
                      f.Nin("status", new[] { BookingStatuses.CheckedIn, BookingStatuses.CheckedOut, BookingStatuses.Cancelled })),
                update, cancellationToken: cancellationToken);
            if (result.MatchedCount == 0)
                throw new InvalidOperationException("The booking was just changed (checked in or cancelled). Refresh and try again");

            if (booking.TryGetValue("guestId", out var guestIdValue) && guestIdValue.IsNumeric)
            {
                var g = r.Guest;
                var guests = _database.GetCollection<BsonDocument>(GuestsCollection);
                var guestUpdate = Builders<BsonDocument>.Update
                    .Set("firstName", g.FirstName.Trim())
                    .Set("lastName", (g.LastName ?? string.Empty).Trim())
                    .Set("email", (g.Email ?? string.Empty).Trim())
                    .Set("phoneNumber", (g.PhoneNumber ?? string.Empty).Trim())
                    .Set("nationality", (g.Nationality ?? string.Empty).Trim())
                    .Set("idType", g.IdType.Trim())
                    .Set("idNumber", g.IdNumber.Trim())
                    .Set("address", (g.Address ?? string.Empty).Trim())
                    .Set("needsDetails", false)
                    .Set("lastModified", now);
                if (g.DateOfBirth.HasValue)
                    guestUpdate = guestUpdate.Set("dateOfBirth", DateTime.SpecifyKind(g.DateOfBirth.Value.Date, DateTimeKind.Utc));

                await guests.UpdateOneAsync(
                    f.Eq("guestId", BsonValue.Create(guestIdValue.ToInt64())), guestUpdate,
                    cancellationToken: cancellationToken);
            }

            return true;
        }
    }
}
