using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>Takes a booking back from "checked in" to "confirmed" (a check-in done by mistake).</summary>
    public class UndoCheckInCommand : IRequest<bool>
    {
        public string BookingId { get; }
        public int UserId { get; }

        public UndoCheckInCommand(string bookingId, int userId)
        {
            BookingId = bookingId;
            UserId = userId;
        }
    }

    /// <summary>
    /// Reverses what the check-in did to the booking: status, who/when, and the price, payment, source, guest count and
    /// requests it overwrote (back to what they were, or removed if they were not there). The guest's own record in
    /// Guests (ID details, contact) is left alone because it may belong to the guest's other bookings.
    /// </summary>
    public class UndoCheckInCommandHandler : IRequestHandler<UndoCheckInCommand, bool>
    {
        private readonly IMongoDatabase _database;

        private readonly ActivityDetails? _activity;

        public UndoCheckInCommandHandler(IMongoDatabase database, ActivityDetails? activity = null)
        {
            _database = database;
            _activity = activity;
        }

        public async Task<bool> Handle(UndoCheckInCommand request, CancellationToken cancellationToken)
        {
            var f = Builders<BsonDocument>.Filter;
            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);

            var booking = await bookings.Find(f.Eq("bookingId", request.BookingId)).FirstOrDefaultAsync(cancellationToken);
            if (booking == null)
                throw new InvalidOperationException($"Booking '{request.BookingId}' not found");
            await BookingActivity.DescribeAsync(_activity, _database, booking, "undid the check-in of", "undo the check-in of", cancellationToken);

            var status = booking.TryGetValue("status", out var s) && s.IsString ? s.AsString : null;
            UndoRules.ValidateUndoCheckIn(status);

            var who = await BookingLog.UserLabelAsync(_database, request.UserId, cancellationToken);
            var update = Builders<BsonDocument>.Update
                .Set("status", BookingStatuses.Confirmed)
                .Set("statusId", BookingStatuses.ConfirmedId)
                .Unset("checkedInAt")
                .Unset("checkedInBy")
                .Unset(PreCheckInSnapshot.Field);

            // Put back what the check-in overwrote (or remove the field when it wasn't there before).
            // Check-ins made before this was recorded have no snapshot, so their details are left as they are.
            var restored = false;
            var after = new Dictionary<string, object?> { ["status"] = BookingStatuses.Confirmed };   // for the log
            if (booking.TryGetValue(PreCheckInSnapshot.Field, out var snap) && snap.IsBsonDocument)
            {
                foreach (var (field, value) in PreCheckInSnapshot.Restore(snap.AsBsonDocument))
                {
                    update = value == null ? update.Unset(field) : update.Set(field, value);
                    after[field] = value == null ? null : BsonTypeMapper.MapToDotNetValue(value);
                }
                restored = true;
            }

            var changes = BookingChanges.Describe(BookingChanges.Values(booking, after.Keys), after);
            var detail = restored ? changes : $"{changes}; guest and payment details kept";
            if (_activity != null) _activity.Changes = detail;

            update = update
                .Push(BookingLog.Field, BookingLog.Entry("Check-in undone", who, detail))
                .Set("lastModified", DateTime.UtcNow);

            var result = await bookings.UpdateOneAsync(
                f.And(f.Eq("bookingId", request.BookingId), f.In("status", new[] { BookingStatuses.CheckedIn, BookingStatuses.LegacyCheckIn })),
                update, cancellationToken: cancellationToken);

            if (result.MatchedCount == 0)
                throw new InvalidOperationException("The booking was just changed. Refresh and try again");
            return true;
        }
    }
}
