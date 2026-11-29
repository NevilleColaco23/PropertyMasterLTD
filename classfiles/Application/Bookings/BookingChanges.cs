using System.Collections;
using System.Globalization;
using MongoDB.Bson;

namespace MyWarehouse.Application.Bookings
{
    /// <summary>
    /// Turns "these booking fields went from A to B" into readable text for the booking's log, e.g.
    /// "Price: (none) → 14088; Payment status: Pending → Paid".
    /// Only fields whose value actually changed are listed.
    /// </summary>
    public static class BookingChanges
    {
        private const string None = "(none)";

        private static readonly Dictionary<string, string> Labels = new()
        {
            ["status"] = "Status",
            ["isConfirmed"] = "Confirmed",
            ["numberOfGuests"] = "Guests",
            ["totalPrice"] = "Price",
            ["paymentStatusId"] = "Payment status",
            ["bookingSourceId"] = "Booking source",
            ["specialRequests"] = "Requests",
            ["amountPaid"] = "Amount paid",
            ["paymentMethod"] = "Payment method",
            ["roomNumber"] = "Room",
            ["checkInDate"] = "Check-in date",
            ["checkOutDate"] = "Check-out date",
            ["cancellationReason"] = "Cancellation reason"
        };

        // The same master-data ids the app uses (Paid / Pending / Cancelled, Walk-in / Phone / OTA)
        private static readonly Dictionary<long, string> PaymentStatuses = new()
        {
            [50000000000000013] = "Paid", [50000000000000012] = "Pending", [50000000000000011] = "Cancelled"
        };

        private static readonly Dictionary<long, string> BookingSources = new()
        {
            [50000000000000002] = "Walk-in", [50000000000000003] = "Phone", [50000000000000004] = "OTA"
        };

        /// <summary>The current values of these fields on a booking document, as plain values (missing fields are left out).</summary>
        public static Dictionary<string, object?> Values(BsonDocument document, IEnumerable<string> fields)
        {
            var values = new Dictionary<string, object?>();
            foreach (var field in fields)
                if (document.TryGetValue(field, out var value) && !value.IsBsonNull)
                    values[field] = BsonTypeMapper.MapToDotNetValue(value);
            return values;
        }

        /// <summary>
        /// One "Label: old → new" per field in <paramref name="after"/> whose value differs from <paramref name="before"/>,
        /// joined with "; ". A field missing from <paramref name="before"/> reads as "(none)"; a null in
        /// <paramref name="after"/> means the field was removed.
        /// </summary>
        public static string Describe(IReadOnlyDictionary<string, object?> before, IReadOnlyDictionary<string, object?> after)
        {
            var changes = new List<string>();
            foreach (var (field, newValue) in after)
            {
                before.TryGetValue(field, out var oldValue);
                var oldText = Format(field, oldValue);
                var newText = Format(field, newValue);
                if (oldText == newText) continue;
                changes.Add($"{Labels.GetValueOrDefault(field, field)}: {oldText} → {newText}");
            }
            return string.Join("; ", changes);
        }

        /// <summary>
        /// Which of the guest's details changed, by name only. The values are left out of the log on purpose: they
        /// include ID and passport numbers, which shouldn't be copied into a history anyone can open.
        /// </summary>
        public static string GuestChanged(BsonDocument? before, IReadOnlyDictionary<string, string?> after)
        {
            if (before == null) return string.Empty;

            var names = new Dictionary<string, string>
            {
                ["firstName"] = "first name", ["lastName"] = "last name", ["email"] = "email", ["phoneNumber"] = "phone",
                ["nationality"] = "nationality", ["idType"] = "ID type", ["idNumber"] = "ID number",
                ["address"] = "address", ["dateOfBirth"] = "date of birth"
            };

            var changed = new List<string>();
            foreach (var (field, newValue) in after)
            {
                if (!names.TryGetValue(field, out var label)) continue;
                var oldValue = before.TryGetValue(field, out var v) && !v.IsBsonNull
                    ? (v.IsValidDateTime ? v.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : v.ToString())
                    : string.Empty;
                if (!string.Equals((oldValue ?? string.Empty).Trim(), (newValue ?? string.Empty).Trim(), StringComparison.Ordinal))
                    changed.Add(label);
            }
            return changed.Count == 0 ? string.Empty : $"Guest details changed: {string.Join(", ", changed)}";
        }

        public static string Format(string field, object? value)
        {
            if (value == null) return field == "status" ? "confirmed" : None;   // bookings with no status read as confirmed

            if (field == "paymentStatusId" && TryLong(value, out var p)) return PaymentStatuses.GetValueOrDefault(p, p.ToString(CultureInfo.InvariantCulture));
            if (field == "bookingSourceId" && TryLong(value, out var s)) return BookingSources.GetValueOrDefault(s, s.ToString(CultureInfo.InvariantCulture));

            return value switch
            {
                DateTime d => d.ToUniversalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture),
                bool b => b ? "Yes" : "No",
                double or float or decimal => Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture),
                string text => string.IsNullOrWhiteSpace(text) ? None : text.Trim(),
                IEnumerable items => JoinItems(items),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? None
            };
        }

        private static string JoinItems(IEnumerable items)
        {
            var parts = items.Cast<object?>().Select(i => Convert.ToString(i, CultureInfo.InvariantCulture)?.Trim())
                .Where(t => !string.IsNullOrEmpty(t)).ToList();
            return parts.Count == 0 ? None : string.Join("; ", parts);
        }

        private static bool TryLong(object value, out long result)
        {
            switch (value)
            {
                case long l: result = l; return true;
                case int i: result = i; return true;
                default: result = 0; return false;
            }
        }
    }
}
