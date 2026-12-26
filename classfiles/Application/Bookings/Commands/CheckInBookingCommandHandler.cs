using System.Globalization;
using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// Checks a guest in: saves the guest's details and ID, confirms the booking, records any payment taken,
    /// and sets status "checkedin" with who and when. The booking's log gets one line with what changed (old → new).
    /// Works on BsonDocument so it also handles bookings whose _id is not a long (e.g. seeded data).
    /// </summary>
    public class CheckInBookingCommandHandler : IRequestHandler<CheckInBookingCommand, bool>
    {
        private const string GuestsCollection = "Guests";

        /// <summary>The booking fields a check-in can change, described in the log.</summary>
        private static readonly string[] LoggedFields =
        {
            "status", "isConfirmed", "numberOfGuests", "totalPrice", "paymentStatusId",
            "bookingSourceId", "specialRequests", "amountPaid", "paymentMethod"
        };

        private readonly IMongoDatabase _database;

        private readonly ActivityDetails? _activity;

        public CheckInBookingCommandHandler(IMongoDatabase database, ActivityDetails? activity = null)
        {
            _database = database;
            _activity = activity;
        }

        public async Task<bool> Handle(CheckInBookingCommand request, CancellationToken cancellationToken)
        {
            var r = request.Request;
            var g = r.Guest;
            var f = Builders<BsonDocument>.Filter;

            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
            var booking = await bookings.Find(f.Eq("bookingId", request.BookingId)).FirstOrDefaultAsync(cancellationToken);
            if (booking == null)
                throw new InvalidOperationException($"Booking '{request.BookingId}' not found");
            await BookingActivity.DescribeAsync(_activity, _database, booking, "checked in", "check in", cancellationToken);

            var status = booking.TryGetValue("status", out var s) && s.IsString ? s.AsString : null;
            var checkIn = booking.GetValue("checkInDate", DateTime.MinValue).ToUniversalTime();
            var checkOut = booking.GetValue("checkOutDate", DateTime.MinValue).ToUniversalTime();
            var today = (r.LocalDate ?? DateTime.UtcNow).Date;

            CheckInRules.Validate(status, checkIn, checkOut, today, r);

            // Two guests can't share a room. A guest who is past their check-out date but was never checked out still has
            // it, so their check-out date doesn't matter; only a stay that starts once this one is over is no obstacle.
            var propertyId = booking.TryGetValue("propertyId", out var pid) && pid.IsNumeric ? pid.ToInt32() : 0;
            var roomNumber = booking.TryGetValue("roomNumber", out var rn) && rn.IsString ? rn.AsString : string.Empty;
            var inHouse = await bookings.Find(f.And(
                    f.Eq("propertyId", propertyId),
                    f.Eq("roomNumber", roomNumber),
                    f.Ne("bookingId", request.BookingId),
                    f.In("status", new[] { BookingStatuses.CheckedIn, BookingStatuses.LegacyCheckIn }),
                    f.Lt("checkInDate", checkOut.Date)))
                .FirstOrDefaultAsync(cancellationToken);
            if (inHouse != null)
                throw new InvalidOperationException(CheckInRules.RoomOccupiedMessage(
                    roomNumber,
                    inHouse.GetValue("bookingId", "").ToString()!,
                    inHouse.GetValue("checkInDate", DateTime.MinValue).ToUniversalTime(),
                    inHouse.GetValue("checkOutDate", DateTime.MinValue).ToUniversalTime()));

            // Payment taken now adds to what was already paid, the same as at check-out
            var paidBefore = booking.TryGetValue("amountPaid", out var ap) && ap.IsNumeric ? ap.ToDouble() : 0;
            var paidAfter = CheckInRules.AmountPaidAfter(paidBefore, r.AmountPaid ?? 0);

            // The guest as it is now, so the log can say which of their details this check-in changed
            var guestsCollection = _database.GetCollection<BsonDocument>(GuestsCollection);
            long? guestId = booking.TryGetValue("guestId", out var guestIdValue) && guestIdValue.IsNumeric ? guestIdValue.ToInt64() : null;
            var guestBefore = guestId == null
                ? null
                : await guestsCollection.Find(f.Eq("guestId", BsonValue.Create(guestId.Value))).FirstOrDefaultAsync(cancellationToken);

            // What the log will say: the booking fields that change (old -> new) and which guest details changed
            var requests = string.IsNullOrWhiteSpace(r.SpecialRequests) ? Array.Empty<string>() : new[] { r.SpecialRequests.Trim() };
            var after = new Dictionary<string, object?>
            {
                ["status"] = BookingStatuses.CheckedIn,
                ["isConfirmed"] = true,
                ["numberOfGuests"] = r.NumberOfGuests,
                ["totalPrice"] = r.TotalPrice,
                ["paymentStatusId"] = r.PaymentStatusId,
                ["bookingSourceId"] = r.BookingSourceId,
                ["specialRequests"] = requests
            };
            if (r.AmountPaid is > 0)
            {
                after["amountPaid"] = paidAfter;
                if (!string.IsNullOrWhiteSpace(r.PaymentMethod)) after["paymentMethod"] = r.PaymentMethod.Trim();
            }

            var guestAfter = new Dictionary<string, string?>
            {
                ["firstName"] = g.FirstName.Trim(), ["lastName"] = (g.LastName ?? string.Empty).Trim(),
                ["email"] = (g.Email ?? string.Empty).Trim(), ["phoneNumber"] = (g.PhoneNumber ?? string.Empty).Trim(),
                ["nationality"] = (g.Nationality ?? string.Empty).Trim(), ["idType"] = g.IdType.Trim(),
                ["idNumber"] = g.IdNumber.Trim(), ["address"] = (g.Address ?? string.Empty).Trim()
            };
            if (g.DateOfBirth.HasValue) guestAfter["dateOfBirth"] = g.DateOfBirth.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var detail = new List<string>();
            if (today.Date < checkIn.Date) detail.Add($"early arrival (booked {checkIn:d MMM yyyy})");
            var changes = BookingChanges.Describe(BookingChanges.Values(booking, LoggedFields), after);
            if (changes.Length > 0) detail.Add(changes);
            var guestChanges = BookingChanges.GuestChanged(guestBefore, guestAfter);
            if (guestChanges.Length > 0) detail.Add(guestChanges);
            if (_activity != null) _activity.Changes = string.Join("; ", detail);

            var who = await BookingLog.UserLabelAsync(_database, r.UserId, cancellationToken);
            var now = DateTime.UtcNow;
            var update = Builders<BsonDocument>.Update
                .Set("numberOfGuests", r.NumberOfGuests)
                .Set("totalPrice", r.TotalPrice)
                .Set("paymentStatusId", r.PaymentStatusId)
                .Set("bookingSourceId", r.BookingSourceId)
                .Set("specialRequests", new BsonArray(requests))
                .Set("isConfirmed", true)
                .Set("status", BookingStatuses.CheckedIn)
                .Set("statusId", BookingStatuses.CheckedInId)
                .Set("checkedInAt", now)
                .Set("checkedInBy", r.UserId)
                .Set(PreCheckInSnapshot.Field, PreCheckInSnapshot.Capture(booking))   // so an undo can put things back
                .Push(BookingLog.Field, BookingLog.Entry("Checked in", who, string.Join("; ", detail)))
                .Set("lastModified", now);

            if (r.AmountPaid is > 0)
            {
                update = update.Set("amountPaid", paidAfter);
                if (!string.IsNullOrWhiteSpace(r.PaymentMethod))
                    update = update.Set("paymentMethod", r.PaymentMethod.Trim());
            }

            // Only if nobody checked in or cancelled it since we read it
            var result = await bookings.UpdateOneAsync(
                f.And(f.Eq("bookingId", request.BookingId),
                      f.Nin("status", new[] { BookingStatuses.CheckedIn, BookingStatuses.LegacyCheckIn, BookingStatuses.CheckedOut, BookingStatuses.Cancelled })),
                update, cancellationToken: cancellationToken);
            if (result.MatchedCount == 0)
                throw new InvalidOperationException("The booking was just changed (checked in or cancelled). Refresh and try again");

            if (guestId != null)
            {
                var guestUpdate = Builders<BsonDocument>.Update
                    .Set("firstName", guestAfter["firstName"])
                    .Set("lastName", guestAfter["lastName"])
                    .Set("email", guestAfter["email"])
                    .Set("phoneNumber", guestAfter["phoneNumber"])
                    .Set("nationality", guestAfter["nationality"])
                    .Set("idType", guestAfter["idType"])
                    .Set("idNumber", guestAfter["idNumber"])
                    .Set("address", guestAfter["address"])
                    .Set("needsDetails", false)
                    .Set("lastModified", now);
                if (g.DateOfBirth.HasValue)
                    guestUpdate = guestUpdate.Set("dateOfBirth", DateTime.SpecifyKind(g.DateOfBirth.Value.Date, DateTimeKind.Utc));

                await guestsCollection.UpdateOneAsync(
                    f.Eq("guestId", BsonValue.Create(guestId.Value)), guestUpdate,
                    cancellationToken: cancellationToken);
            }

            return true;
        }
    }
}
