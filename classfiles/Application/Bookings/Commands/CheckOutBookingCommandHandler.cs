using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// Checks a guest out: records any payment taken, sets status "checkedout" with who and when, and, when the guest
    /// leaves before the booked date, shortens the stay so the room is free for new bookings from today.
    /// Works on BsonDocument so it also handles bookings whose _id is not a long (e.g. seeded data).
    /// </summary>
    public class CheckOutBookingCommandHandler : IRequestHandler<CheckOutBookingCommand, bool>
    {
        private readonly IMongoDatabase _database;

        private readonly ActivityDetails? _activity;

        public CheckOutBookingCommandHandler(IMongoDatabase database, ActivityDetails? activity = null)
        {
            _database = database;
            _activity = activity;
        }

        public async Task<bool> Handle(CheckOutBookingCommand request, CancellationToken cancellationToken)
        {
            var r = request.Request;
            var f = Builders<BsonDocument>.Filter;

            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
            var booking = await bookings.Find(f.Eq("bookingId", request.BookingId)).FirstOrDefaultAsync(cancellationToken);
            if (booking == null)
                throw new InvalidOperationException($"Booking '{request.BookingId}' not found");
            await BookingActivity.DescribeAsync(_activity, _database, booking, "checked out", "check out", cancellationToken);

            var status = booking.TryGetValue("status", out var s) && s.IsString ? s.AsString : null;
            var checkIn = booking.GetValue("checkInDate", DateTime.MinValue).ToUniversalTime();
            var checkOut = booking.GetValue("checkOutDate", DateTime.MinValue).ToUniversalTime();
            var totalPrice = booking.TryGetValue("totalPrice", out var tp) && tp.IsNumeric ? tp.ToDouble() : 0;
            var paidBefore = booking.TryGetValue("amountPaid", out var ap) && ap.IsNumeric ? ap.ToDouble() : 0;
            var paymentStatusId = booking.TryGetValue("paymentStatusId", out var ps) && ps.IsNumeric ? ps.ToInt64() : 0;
            var today = (r.LocalDate ?? DateTime.UtcNow).Date;

            CheckOutRules.Validate(status, checkOut, today, totalPrice, paidBefore, paymentStatusId, r);

            var who = await BookingLog.UserLabelAsync(_database, r.UserId, cancellationToken);
            var now = DateTime.UtcNow;
            var update = Builders<BsonDocument>.Update
                .Set("status", BookingStatuses.CheckedOut)
                .Set("statusId", BookingStatuses.CheckedOutId)
                .Set("checkedOutAt", now)
                .Set("checkedOutBy", r.UserId)
                .Set("lastModified", now);
            var logDetail = new List<string>();
            var after = new Dictionary<string, object?> { ["status"] = BookingStatuses.CheckedOut };   // for the log

            if (!string.IsNullOrWhiteSpace(r.Notes))
                update = update.Set("checkOutNotes", r.Notes.Trim());

            // Payment taken now adds to what was already paid; a full payment marks the booking Paid
            if (r.AmountReceived is > 0)
            {
                update = update.Set("amountPaid", Math.Round(paidBefore + r.AmountReceived.Value, 2));
                if (!string.IsNullOrWhiteSpace(r.PaymentMethod))
                    update = update.Set("paymentMethod", r.PaymentMethod.Trim());
                if (CheckOutRules.BalanceDue(totalPrice, paidBefore, r.AmountReceived, paymentStatusId) == 0)
                {
                    update = update.Set("paymentStatusId", BookingStatuses.PaidPaymentStatusId);
                    after["paymentStatusId"] = BookingStatuses.PaidPaymentStatusId;
                }
                after["amountPaid"] = Math.Round(paidBefore + r.AmountReceived.Value, 2);
                if (!string.IsNullOrWhiteSpace(r.PaymentMethod)) after["paymentMethod"] = r.PaymentMethod.Trim();

                // Remember what this changed so an undo can reverse exactly it
                update = update
                    .Set("checkOutPaymentAmount", r.AmountReceived.Value)
                    .Set("paymentStatusBeforeCheckOut", paymentStatusId);
            }

            // Leaving early: shorten the stay (keeping the booked date) so the room frees up from today.
            // A same-day leaver is still charged for the night they arrived.
            if (today < checkOut.Date)
            {
                var newCheckOut = DateTime.SpecifyKind(
                    today > checkIn.Date ? today : checkIn.Date.AddDays(1), DateTimeKind.Utc);
                update = update
                    .Set("scheduledCheckOutDate", checkOut)
                    .Set("checkOutDate", newCheckOut);
                after["checkOutDate"] = newCheckOut;
                logDetail.Add("early check-out, stay shortened");
            }
            var changes = BookingChanges.Describe(BookingChanges.Values(booking, after.Keys), after);
            if (changes.Length > 0) logDetail.Add(changes);
            if (!string.IsNullOrWhiteSpace(r.Notes)) logDetail.Add($"Notes: {r.Notes.Trim()}");
            if (_activity != null) _activity.Changes = string.Join("; ", logDetail);
            update = update.Push(BookingLog.Field, BookingLog.Entry("Checked out", who, string.Join("; ", logDetail)));

            // Only if nobody checked out or cancelled it since we read it
            var result = await bookings.UpdateOneAsync(
                f.And(f.Eq("bookingId", request.BookingId),
                      f.Nin("status", new[] { BookingStatuses.CheckedOut, BookingStatuses.Cancelled })),
                update, cancellationToken: cancellationToken);
            if (result.MatchedCount == 0)
                throw new InvalidOperationException("The booking was just changed (checked out or cancelled). Refresh and try again");

            return true;
        }
    }
}
