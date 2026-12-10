using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.UserActivity.Services;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// Saves the details staff add to a quick booking and (optionally) confirms it. The booking's log gets one line
    /// with every field that changed (old → new).
    /// Works on BsonDocument so it also handles bookings whose _id is not a long (e.g. seeded data).
    /// </summary>
    public class UpdateBookingDetailsCommandHandler : IRequestHandler<UpdateBookingDetailsCommand, bool>
    {
        private const string GuestsCollection = "Guests";

        /// <summary>The booking fields this screen can change, described in the log.</summary>
        private static readonly string[] LoggedFields =
        {
            "numberOfGuests", "totalPrice", "paymentStatusId", "bookingSourceId", "specialRequests", "isConfirmed"
        };

        private readonly IMongoDatabase _database;
        private readonly ICurrentUserService _currentUser;
        private readonly ActivityDetails? _activity;

        public UpdateBookingDetailsCommandHandler(IMongoDatabase database, ICurrentUserService currentUser, ActivityDetails? activity = null)
        {
            _database = database;
            _currentUser = currentUser;
            _activity = activity;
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
            await BookingActivity.DescribeAsync(_activity, _database, booking,
                d.IsConfirmed ? "confirmed" : "updated the details of",
                d.IsConfirmed ? "confirm" : "update the details of", cancellationToken);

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

            // The guest as it is now, so the log can say which of their details changed
            var guestsCollection = _database.GetCollection<BsonDocument>(GuestsCollection);
            BsonDocument? guestBefore = null;
            long? guestId = booking.TryGetValue("guestId", out var guestIdValue) && guestIdValue.IsNumeric ? guestIdValue.ToInt64() : null;
            if (guestId != null)
                guestBefore = await guestsCollection.Find(Builders<BsonDocument>.Filter.Eq("guestId", BsonValue.Create(guestId.Value)))
                    .FirstOrDefaultAsync(cancellationToken);

            // What the log will say: the booking fields that change (old -> new) and which guest details changed
            var requests = string.IsNullOrWhiteSpace(d.SpecialRequests) ? Array.Empty<string>() : new[] { d.SpecialRequests.Trim() };
            var after = new Dictionary<string, object?>
            {
                ["numberOfGuests"] = d.NumberOfGuests,
                ["totalPrice"] = d.TotalPrice,
                ["paymentStatusId"] = d.PaymentStatusId,
                ["bookingSourceId"] = d.BookingSourceId,
                ["specialRequests"] = requests,
                ["isConfirmed"] = d.IsConfirmed
            };
            var guestAfter = new Dictionary<string, string?>
            {
                ["firstName"] = guest.FirstName.Trim(), ["lastName"] = (guest.LastName ?? string.Empty).Trim(),
                ["email"] = (guest.Email ?? string.Empty).Trim(), ["phoneNumber"] = (guest.PhoneNumber ?? string.Empty).Trim(),
                ["nationality"] = (guest.Nationality ?? string.Empty).Trim()
            };

            var detail = new List<string>();
            var changes = BookingChanges.Describe(BookingChanges.Values(booking, LoggedFields), after);
            if (changes.Length > 0) detail.Add(changes);
            var guestChanges = BookingChanges.GuestChanged(guestBefore, guestAfter);
            if (guestChanges.Length > 0) detail.Add(guestChanges);
            if (detail.Count == 0) detail.Add("no changes");
            if (_activity != null) _activity.Changes = string.Join("; ", detail);

            var who = await BookingLog.UserLabelAsync(_database, _currentUser.UserId, cancellationToken);
            var now = DateTime.UtcNow;

            var bookingUpdate = Builders<BsonDocument>.Update
                .Set("numberOfGuests", d.NumberOfGuests)
                .Set("totalPrice", d.TotalPrice)
                .Set("paymentStatusId", d.PaymentStatusId)
                .Set("bookingSourceId", d.BookingSourceId)
                .Set("specialRequests", new BsonArray(requests))
                .Set("isConfirmed", d.IsConfirmed)
                .Push(BookingLog.Field, BookingLog.Entry(
                    d.IsConfirmed ? "Booking confirmed" : "Details saved", who, string.Join("; ", detail)))
                .Set("lastModified", now);
            await bookings.UpdateOneAsync(bookingFilter, bookingUpdate, cancellationToken: cancellationToken);

            if (guestId != null)
            {
                var guestFilter = Builders<BsonDocument>.Filter.Eq("guestId", BsonValue.Create(guestId.Value));
                var guestUpdate = Builders<BsonDocument>.Update
                    .Set("firstName", guestAfter["firstName"])
                    .Set("lastName", guestAfter["lastName"])
                    .Set("email", guestAfter["email"])
                    .Set("phoneNumber", guestAfter["phoneNumber"])
                    .Set("nationality", guestAfter["nationality"])
                    .Set("needsDetails", !d.IsConfirmed)
                    .Set("lastModified", now);
                await guestsCollection.UpdateOneAsync(guestFilter, guestUpdate, cancellationToken: cancellationToken);
            }

            return true;
        }
    }
}
