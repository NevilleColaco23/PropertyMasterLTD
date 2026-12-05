using MongoDB.Bson;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.Reports
{
    /// <summary>
    /// One headline number above a report's table. Format: number | currency | percent | text.
    /// Previous is the same figure for the period just before (same length); Better says which direction is good news
    /// ("higher" or "lower"), so the screen can colour the change.
    /// </summary>
    public sealed record ReportMetric(string Label, object? Value, string Format = "number", object? Previous = null, string Better = "higher");

    /// <summary>One table column. Format: text | number | currency | percent | date. Row values are looked up by Key. Total: show a sum in the footer.</summary>
    public sealed record ReportColumn(string Key, string Label, string Format = "text", bool Total = false);

    /// <summary>Every report returns this shape, so one screen can show any of them.</summary>
    public sealed class ReportResult
    {
        public string Key { get; init; } = "";
        public string Title { get; init; } = "";
        public string Description { get; init; } = "";

        /// <summary>The single currency of the figures, or null when the rows mix currencies (then money shows as plain numbers).</summary>
        public string? Currency { get; init; }

        public List<ReportMetric> Summary { get; init; } = new();
        public List<ReportColumn> Columns { get; init; } = new();
        public List<Dictionary<string, object?>> Rows { get; init; } = new();
    }

    /// <summary>The booking fields the reports need, read tolerantly from a Bookings document.</summary>
    public sealed record ReportBooking(
        string BookingId, int PropertyId, long GuestId, string Room,
        DateTime CheckIn, DateTime CheckOut, int Guests,
        double Total, double Tax, double Paid,
        string Status, string Currency, long SourceId,
        DateTime? CancelledAt, string? CancellationReason, DateTime LastModified)
    {
        public bool IsCancelled => Status == BookingStatuses.Cancelled;

        /// <summary>Nights stayed, never less than one.</summary>
        public int Nights => Math.Max(1, (CheckOut.Date - CheckIn.Date).Days);

        public double Balance => Math.Max(0, Total - Paid);

        public static ReportBooking FromDocument(BsonDocument d)
        {
            var status = (Str(d, "status", "Status") ?? BookingStatuses.Confirmed).Trim().ToLowerInvariant();
            if (status == "canceled") status = BookingStatuses.Cancelled;

            var total = Num(d, "totalPrice");
            var paid = Num(d, "amountPaid");
            // A booking marked Paid with no amount recorded counts as fully paid
            if (!d.Contains("amountPaid") && Long(d, "paymentStatusId") == BookingStatuses.PaidPaymentStatusId) paid = total;

            return new ReportBooking(
                BookingId: Str(d, "bookingId") ?? Str(d, "_id") ?? "",
                PropertyId: (int)Long(d, "propertyId", "PropertyId"),
                GuestId: Long(d, "guestId"),
                Room: Str(d, "roomNumber") ?? "",
                CheckIn: Date(d, "checkInDate", "checkinDate") ?? DateTime.MinValue,
                CheckOut: Date(d, "checkOutDate", "checkoutDate") ?? DateTime.MinValue,
                Guests: (int)Long(d, "numberOfGuests"),
                Total: total, Tax: Num(d, "taxAmount"), Paid: paid,
                Status: status, Currency: Str(d, "currency") ?? "",
                SourceId: Long(d, "bookingSourceId"),
                CancelledAt: Date(d, "cancelledAt"),
                CancellationReason: Str(d, "cancellationReason"),
                LastModified: Date(d, "lastModified") ?? DateTime.MinValue);
        }

        private static string? Str(BsonDocument d, params string[] names)
        {
            foreach (var n in names)
                if (d.TryGetValue(n, out var v) && !v.IsBsonNull) return v.ToString();
            return null;
        }

        private static double Num(BsonDocument d, string name) =>
            d.TryGetValue(name, out var v) && v.IsNumeric ? v.ToDouble() : 0;

        private static long Long(BsonDocument d, params string[] names)
        {
            foreach (var n in names)
                if (d.TryGetValue(n, out var v) && v.IsNumeric) return v.ToInt64();
            return 0;
        }

        private static DateTime? Date(BsonDocument d, params string[] names)
        {
            foreach (var n in names)
                if (d.TryGetValue(n, out var v) && v.IsValidDateTime) return v.ToUniversalTime();
            return null;
        }
    }
}
