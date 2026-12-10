using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Bookings.Commands 
{
    /// <summary>How the new room charge is worked out.</summary>
    public static class RepriceModes
    {
        /// <summary>New nightly rate x the booking's nights</summary>
        public const string Rate = "rate";
        /// <summary>The current total less a percentage or an amount</summary>
        public const string Discount = "discount";
        /// <summary>A new total typed in</summary>
        public const string Total = "total";
    }

    /// <summary>What staff fill in to reprice a booking's room charge.</summary>
    public class RepriceBookingRequest
    {
        public int UserId { get; set; }

        /// <summary>rate, discount or total (see <see cref="RepriceModes"/>).</summary>
        public string Mode { get; set; } = RepriceModes.Total;

        /// <summary>Mode rate: the new price per night.</summary>
        public double? RatePerNight { get; set; }

        /// <summary>Mode discount: a percentage (0-100) off the current total...</summary>
        public double? DiscountPercent { get; set; }
        /// <summary>...or an amount off it (one of the two).</summary>
        public double? DiscountAmount { get; set; }

        /// <summary>Mode total: the new total.</summary>
        public double? NewTotal { get; set; }

        /// <summary>Why the price changed; kept in the booking's history. Required.</summary>
        public string? Reason { get; set; }
    }

    public sealed record RepriceBookingCommand(string BookingId, RepriceBookingRequest Request) : IRequest<RepriceResult>;

    /// <param name="TotalPrice">The new total</param>
    /// <param name="AmountPaid">What counts as paid after the change</param>
    /// <param name="BalanceDue">Still owed (0 when settled)</param>
    /// <param name="Overpaid">Paid beyond the new total: a refund may be due</param>
    public sealed record RepriceResult(double TotalPrice, double AmountPaid, double BalanceDue, double Overpaid, bool MarkedPaid);

    /// <summary>The repricing rules, free of database code so they can be tested. Throws InvalidOperationException with a message staff can read.</summary>
    public static class RepriceRules
    {
        public const double MaxTotal = 10_000_000;
        public const int MaxReasonLength = 300;

        /// <summary>Nights between the dates, at least 1 (a same-day stay is charged one night).</summary>
        public static int Nights(DateTime checkIn, DateTime checkOut) => Math.Max(1, (int)Math.Round((checkOut.Date - checkIn.Date).TotalDays));

        /// <summary>The new total the request asks for, rounded to cents.</summary>
        public static double NewTotal(RepriceBookingRequest r, double currentTotal, int nights)
        {
            double total;
            switch ((r.Mode ?? "").Trim().ToLowerInvariant())
            {
                case RepriceModes.Rate:
                    if (r.RatePerNight is not double rate || rate < 0)
                        throw new InvalidOperationException("Enter the new price per night");
                    total = rate * nights;
                    break;

                case RepriceModes.Discount:
                    if (r.DiscountPercent is double pct)
                    {
                        if (pct <= 0 || pct > 100) throw new InvalidOperationException("The discount must be between 0 and 100%");
                        total = currentTotal * (1 - pct / 100);
                    }
                    else if (r.DiscountAmount is double amount)
                    {
                        if (amount <= 0) throw new InvalidOperationException("Enter the discount amount");
                        if (amount > currentTotal) throw new InvalidOperationException("The discount can't be more than the current total");
                        total = currentTotal - amount;
                    }
                    else throw new InvalidOperationException("Enter a discount percentage or amount");
                    break;

                case RepriceModes.Total:
                    if (r.NewTotal is not double t || t < 0) throw new InvalidOperationException("Enter the new total");
                    total = t;
                    break;

                default:
                    throw new InvalidOperationException("Choose how to reprice: by nightly rate, discount or new total");
            }
            return Math.Round(total, 2);
        }

        public static void Validate(string? status, double currentTotal, double newTotal, string? reason)
        {
            if (string.Equals(status, BookingStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A cancelled booking can't be repriced");
            if (newTotal > MaxTotal)
                throw new InvalidOperationException("The new total is too large");
            if (Math.Abs(newTotal - Math.Round(currentTotal, 2)) < 0.005)
                throw new InvalidOperationException("The new total is the same as the current one");
            var why = (reason ?? "").Trim();
            if (why.Length == 0) throw new InvalidOperationException("Give a reason for the price change");
            if (why.Length > MaxReasonLength) throw new InvalidOperationException($"Keep the reason under {MaxReasonLength} characters");
        }

        /// <summary>
        /// Payment after the change. A booking marked Paid counts its old total as paid even when no amount was recorded,
        /// so a higher price leaves exactly the difference owed (and is no longer "Paid"); a lower one stays Paid, and
        /// anything paid beyond the new total is reported as overpaid.
        /// </summary>
        public static RepriceResult Settle(double oldTotal, double newTotal, double amountPaid, bool markedPaid)
        {
            var paid = markedPaid ? Math.Max(amountPaid, oldTotal) : amountPaid;
            paid = Math.Round(paid, 2);
            var due = Math.Round(Math.Max(0, newTotal - paid), 2);
            var over = Math.Round(Math.Max(0, paid - newTotal), 2);
            return new RepriceResult(newTotal, paid, due, over, MarkedPaid: due == 0 && (markedPaid || paid > 0));
        }
    }

    /// <summary>
    /// Changes a booking's room charge (totalPrice), keeps the payment status right, and writes who, what and why into
    /// the booking's history. Works on BsonDocument like the other booking commands, so seeded bookings work too.
    /// </summary>
    public class RepriceBookingCommandHandler : IRequestHandler<RepriceBookingCommand, RepriceResult>
    {
        private readonly IMongoDatabase _database;

        private readonly ActivityDetails? _activity;

        public RepriceBookingCommandHandler(IMongoDatabase database, ActivityDetails? activity = null)
        {
            _database = database;
            _activity = activity;
        }

        public async Task<RepriceResult> Handle(RepriceBookingCommand request, CancellationToken cancellationToken)
        {
            var r = request.Request;
            var f = Builders<BsonDocument>.Filter;
            var bookings = _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection);
            var booking = await bookings.Find(f.Eq("bookingId", request.BookingId)).FirstOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException($"Booking '{request.BookingId}' not found");
            await BookingActivity.DescribeAsync(_activity, _database, booking, "repriced", "reprice", cancellationToken);

            var status = booking.TryGetValue("status", out var s) && s.IsString ? s.AsString : null;
            var checkIn = booking.GetValue("checkInDate", DateTime.MinValue).ToUniversalTime();
            var checkOut = booking.GetValue("checkOutDate", DateTime.MinValue).ToUniversalTime();
            var oldTotal = booking.TryGetValue("totalPrice", out var tp) && tp.IsNumeric ? tp.ToDouble() : 0;
            var paid = booking.TryGetValue("amountPaid", out var ap) && ap.IsNumeric ? ap.ToDouble() : 0;
            var paymentStatusId = booking.TryGetValue("paymentStatusId", out var ps) && ps.IsNumeric ? ps.ToInt64() : 0;
            var markedPaid = paymentStatusId == BookingStatuses.PaidPaymentStatusId;

            var nights = RepriceRules.Nights(checkIn, checkOut);
            var newTotal = RepriceRules.NewTotal(r, oldTotal, nights);
            RepriceRules.Validate(status, oldTotal, newTotal, r.Reason);
            var result = RepriceRules.Settle(oldTotal, newTotal, paid, markedPaid);

            var now = DateTime.UtcNow;
            var update = Builders<BsonDocument>.Update
                .Set("totalPrice", newTotal)
                .Set("lastModified", now);
            if (Math.Abs(result.AmountPaid - paid) >= 0.005) update = update.Set("amountPaid", result.AmountPaid);
            if (result.MarkedPaid != markedPaid)
                update = update.Set("paymentStatusId", result.MarkedPaid ? BookingStatuses.PaidPaymentStatusId : PendingPaymentStatusId);

            var who = await BookingLog.UserLabelAsync(_database, r.UserId, cancellationToken);
            var detail = Describe(r, oldTotal, newTotal, nights, result, markedPaid);
            if (_activity != null) _activity.Changes = detail;
            update = update.Push(BookingLog.Field, BookingLog.Entry("Repriced", who, detail));

            // Only if the price wasn't changed (or the booking cancelled) since we read it
            var saved = await bookings.UpdateOneAsync(
                f.And(f.Eq("bookingId", request.BookingId), f.Ne("status", BookingStatuses.Cancelled), PriceIs(oldTotal)),
                update, cancellationToken: cancellationToken);
            if (saved.MatchedCount == 0)
                throw new InvalidOperationException("The booking was just changed by someone else. Refresh and try again");

            return result;
        }

        /// <summary>"Pending" in the payment status list (see PAYMENT_STATUSES in the app).</summary>
        public const long PendingPaymentStatusId = 50000000000000012;

        private static FilterDefinition<BsonDocument> PriceIs(double oldTotal)
        {
            var f = Builders<BsonDocument>.Filter;
            return oldTotal == 0 ? f.Or(f.Exists("totalPrice", false), f.Eq("totalPrice", 0), f.Eq("totalPrice", BsonNull.Value)) : f.Eq("totalPrice", oldTotal);
        }

        private static string Describe(RepriceBookingRequest r, double oldTotal, double newTotal, int nights, RepriceResult result, bool wasPaid)
        {
            var how = (r.Mode ?? "").ToLowerInvariant() switch
            {
                RepriceModes.Rate => $"rate {r.RatePerNight:0.##}/night x {nights} {(nights == 1 ? "night" : "nights")}",
                RepriceModes.Discount when r.DiscountPercent is double p => $"{p:0.##}% discount",
                RepriceModes.Discount => $"discount of {r.DiscountAmount:0.##}",
                _ => "new total"
            };
            var parts = new List<string> { $"Total {oldTotal:0.##} -> {newTotal:0.##} ({how})", $"Reason: {(r.Reason ?? "").Trim()}" };
            if (result.BalanceDue > 0) parts.Add($"balance due {result.BalanceDue:0.##}");
            if (result.Overpaid > 0) parts.Add($"overpaid by {result.Overpaid:0.##}, refund may be due");
            if (wasPaid && !result.MarkedPaid) parts.Add("no longer marked Paid");
            return string.Join("; ", parts);
        }
    }
}
