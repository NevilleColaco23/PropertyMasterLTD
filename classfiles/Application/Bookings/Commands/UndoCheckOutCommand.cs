using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.RoomBlocks;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    public class UndoCheckOutResult
    {
        /// <summary>True when an early check-out had shortened the stay and the original dates were put back.</summary>
        public bool StayRestored { get; set; }

        /// <summary>Set when something couldn't be put back; shown to staff.</summary>
        public string? Warning { get; set; }
    }

    /// <summary>Takes a guest back from "checked out" to "checked in" (a check-out done by mistake).</summary>
    public class UndoCheckOutCommand : IRequest<UndoCheckOutResult>
    {
        public string BookingId { get; }
        public int UserId { get; }

        public UndoCheckOutCommand(string bookingId, int userId)
        {
            BookingId = bookingId;
            UserId = userId;
        }
    }

    /// <summary>
    /// Reverses what the check-out did: status, who/when and notes, plus the payment taken at check-out and, for an
    /// early check-out, the shortened stay (when the room is still free for the original dates).
    /// </summary>
    public class UndoCheckOutCommandHandler : IRequestHandler<UndoCheckOutCommand, UndoCheckOutResult>
    {
        private readonly IMongoDatabase _database;

        private readonly ActivityDetails? _activity;

        public UndoCheckOutCommandHandler(IMongoDatabase database, ActivityDetails? activity = null)
        {
            _database = database;
            _activity = activity;
        }

        public async Task<UndoCheckOutResult> Handle(UndoCheckOutCommand request, CancellationToken cancellationToken)
        {
            var f = Builders<BsonDocument>.Filter;
            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);

            var booking = await bookings.Find(f.Eq("bookingId", request.BookingId)).FirstOrDefaultAsync(cancellationToken);
            if (booking == null)
                throw new InvalidOperationException($"Booking '{request.BookingId}' not found");
            await BookingActivity.DescribeAsync(_activity, _database, booking, "undid the check-out of", "undo the check-out of", cancellationToken);

            var status = booking.TryGetValue("status", out var s) && s.IsString ? s.AsString : null;
            UndoRules.ValidateUndoCheckOut(status);

            var propertyId = booking.TryGetValue("propertyId", out var pid) && pid.IsNumeric ? pid.ToInt32() : 0;
            var roomNumber = booking.TryGetValue("roomNumber", out var rn) && rn.IsString ? rn.AsString : string.Empty;
            var checkIn = booking.GetValue("checkInDate", DateTime.MinValue).ToUniversalTime();
            var currentCheckOut = booking.GetValue("checkOutDate", DateTime.MinValue).ToUniversalTime();
            DateTime? bookedEnd = booking.TryGetValue("scheduledCheckOutDate", out var bookedEndValue) && bookedEndValue.IsValidDateTime
                ? bookedEndValue.ToUniversalTime()
                : null;

            // Undoing puts this guest back in the room for the whole stay (up to the originally booked end after an early
            // check-out). Refuse only if a guest checked in to the room is there at the same time: two guests can't share
            // a room. A checked-in booking on other dates is no obstacle.
            var stayEnd = UndoRules.StayEnd(currentCheckOut, bookedEnd);
            var inHouse = await bookings.Find(f.And(
                    f.Eq("propertyId", propertyId),
                    f.Eq("roomNumber", roomNumber),
                    f.Ne("bookingId", request.BookingId),
                    f.In("status", new[] { BookingStatuses.CheckedIn, BookingStatuses.LegacyCheckIn }),
                    f.Lt("checkInDate", stayEnd),
                    f.Gt("checkOutDate", checkIn)))
                .FirstOrDefaultAsync(cancellationToken);
            if (inHouse != null)
                throw new InvalidOperationException(UndoRules.RoomOccupiedMessage(
                    roomNumber,
                    inHouse.GetValue("bookingId", "").AsString,
                    inHouse.GetValue("checkInDate", DateTime.MinValue).ToUniversalTime(),
                    inHouse.GetValue("checkOutDate", DateTime.MinValue).ToUniversalTime()));

            var after = new Dictionary<string, object?> { ["status"] = BookingStatuses.CheckedIn };   // for the log
            var update = Builders<BsonDocument>.Update
                .Set("status", BookingStatuses.CheckedIn)
                .Set("statusId", BookingStatuses.CheckedInId)
                .Unset("checkedOutAt")
                .Unset("checkedOutBy")
                .Unset("checkOutNotes")
                .Unset("checkOutPaymentAmount")
                .Unset("paymentStatusBeforeCheckOut")
                .Set("lastModified", DateTime.UtcNow);

            // Take back the payment recorded at check-out (only known for check-outs made since this was tracked)
            if (booking.TryGetValue("checkOutPaymentAmount", out var cop) && cop.IsNumeric)
            {
                var paid = booking.TryGetValue("amountPaid", out var ap) && ap.IsNumeric ? ap.ToDouble() : 0;
                var paidAfter = UndoRules.AmountPaidAfterUndo(paid, cop.ToDouble());
                update = paidAfter > 0
                    ? update.Set("amountPaid", paidAfter)
                    : update.Unset("amountPaid").Unset("paymentMethod");   // nothing was paid before this check-out
                after["amountPaid"] = paidAfter > 0 ? paidAfter : null;
                if (paidAfter <= 0) after["paymentMethod"] = null;
                if (booking.TryGetValue("paymentStatusBeforeCheckOut", out var before) && before.IsNumeric)
                {
                    update = update.Set("paymentStatusId", before.ToInt64());
                    after["paymentStatusId"] = before.ToInt64();
                }
            }

            // An early check-out shortened the stay: put the booked dates back if the room is still free for them
            var result = new UndoCheckOutResult();
            if (booking.TryGetValue("scheduledCheckOutDate", out var sched) && sched.IsValidDateTime
                && sched.ToUniversalTime() > currentCheckOut)
            {
                var scheduled = sched.ToUniversalTime();

                var clash = await bookings.Find(f.And(
                        f.Eq("propertyId", propertyId),
                        f.Eq("roomNumber", roomNumber),
                        f.Ne("bookingId", request.BookingId),
                        f.Nin("status", new[] { BookingStatuses.Cancelled, "Cancelled", "canceled", "Canceled" }),
                        f.Lt("checkInDate", scheduled),
                        f.Gt("checkOutDate", currentCheckOut)))
                    .FirstOrDefaultAsync(cancellationToken);
                var block = await RoomBlockAvailability.FindOverlappingBlockAsync(
                    _database, propertyId, roomNumber, currentCheckOut, scheduled, cancellationToken);

                if (clash == null && block == null)
                {
                    update = update.Set("checkOutDate", scheduled).Unset("scheduledCheckOutDate");
                    after["checkOutDate"] = scheduled;
                    result.StayRestored = true;
                }
                else
                {
                    result.Warning = $"The room has been taken from {currentCheckOut:d MMM yyyy}, so the stay stays shortened. " +
                                     "Move the other booking if the guest should stay longer.";
                }
            }

            var who = await BookingLog.UserLabelAsync(_database, request.UserId, cancellationToken);
            var detail = BookingChanges.Describe(BookingChanges.Values(booking, after.Keys), after);
            if (result.Warning != null) detail += "; stay left shortened, room taken";
            if (_activity != null) _activity.Changes = detail;
            update = update.Push(BookingLog.Field, BookingLog.Entry("Check-out undone", who, detail));

            var updated = await bookings.UpdateOneAsync(
                f.And(f.Eq("bookingId", request.BookingId), f.Eq("status", BookingStatuses.CheckedOut)),
                update, cancellationToken: cancellationToken);
            if (updated.MatchedCount == 0)
                throw new InvalidOperationException("The booking was just changed. Refresh and try again");

            return result;
        }
    }
}
