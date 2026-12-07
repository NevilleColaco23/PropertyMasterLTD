using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using PropertyMaster.Domain.Common;

namespace PropertyMaster.Domain.Bookings
{
    public static class BookingStatuses
    {
        public const string Confirmed = "confirmed";
        public const string Cancelled = "cancelled";
        public const string CheckedIn = "checkedin";
        public const string CheckedOut = "checkedout";

        /// <summary>
        /// Seeded data uses "checkin" for a guest who is in the house. Treated as checked in when checking out.
        /// </summary>
        public const string LegacyCheckIn = "checkin";

        /// <summary>Master-data id of the "Paid" payment status.</summary>
        public const long PaidPaymentStatusId = 50000000000000013;

        // Ids of the rows in the BookingStatuses master collection (same id style as payment status and booking source).
        // The booking stores both the name (status) and this id (statusId).
        public const long ConfirmedId = 50000000000000021;
        public const long CheckedInId = 50000000000000022;
        public const long CheckedOutId = 50000000000000023;
        public const long CancelledId = 50000000000000024;

        /// <summary>
        /// The master id for a status name. A booking with no status reads as confirmed, and the old seeded names
        /// ("checkin", "checkout") map to checked in / checked out. An unknown name throws, so a typo can't
        /// quietly write the wrong id.
        /// </summary>
        public static long IdOf(string? status) => status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "confirmed" => ConfirmedId,
            "checkedin" or "checkin" => CheckedInId,
            "checkedout" or "checkout" => CheckedOutId,
            "cancelled" or "canceled" => CancelledId,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown booking status")
        };
    }

    public class Bookings : IEntity<long>
    {
        [BsonId]
        public long Id { get; set; } // MongoDB's _id field (stored as Int64)

        // The custom booking ID, which is alphanumeric string
        [BsonElement("bookingId")]
        public string BookingId { get; set; }

        // Reference to the Property this booking belongs to
        [BsonElement("propertyId")]
        public int PropertyId { get; set; }

        // References to Guest and Staff collections (Int64 in MongoDB, so long in C#)
        [BsonElement("guestId")]
        public long GuestId { get; set; }

        [BsonElement("staffId")]
        public long StaffId { get; set; }

        // Reference to the Room number (string in MongoDB)
        [BsonElement("roomNumber")]
        public string RoomNumber { get; set; }

        // Date fields
        [BsonElement("bookingDate")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)] // Store as UTC
        public DateTime BookingDate { get; set; }

        [BsonElement("checkInDate")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)] // Store as UTC
        public DateTime CheckInDate { get; set; }

        [BsonElement("checkOutDate")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)] // Store as UTC
        public DateTime CheckOutDate { get; set; }

        // Other booking details
        [BsonElement("numberOfGuests")]
        public int NumberOfGuests { get; set; }

        [BsonElement("totalPrice")]
        public double TotalPrice { get; set; } // Use double for floating point numbers

        // References to master collections (Int64 in MongoDB)
        [BsonElement("paymentStatusId")]
        public long PaymentStatusId { get; set; }

        [BsonElement("bookingSourceId")]
        public long BookingSourceId { get; set; }

        // Array of strings for special requests
        [BsonElement("specialRequests")]
        public List<string> SpecialRequests { get; set; }

        // Party split (numberOfGuests = adults + children) and stay length, stored so reports don't recompute them
        [BsonElement("adults")]
        [BsonIgnoreIfNull]
        public int? Adults { get; set; }

        [BsonElement("children")]
        [BsonIgnoreIfNull]
        public int? Children { get; set; }

        [BsonElement("nights")]
        [BsonIgnoreIfNull]
        public int? Nights { get; set; }

        [BsonElement("remarks")]
        [BsonIgnoreIfNull]
        public string? Remarks { get; set; }

        [BsonElement("roomPreferences")]
        [BsonIgnoreIfNull]
        public string? RoomPreferences { get; set; }

        // Tax is entered by hand for now; to be calculated automatically later
        [BsonElement("taxAmount")]
        [BsonIgnoreIfNull]
        public double? TaxAmount { get; set; }

        [BsonElement("currency")]
        [BsonIgnoreIfNull]
        public string? Currency { get; set; }

        // Boolean for confirmation status
        [BsonElement("isConfirmed")]
        public bool IsConfirmed { get; set; }

        // Lifecycle status. "confirmed" (default) or "cancelled". Separate from IsConfirmed, which only says whether
        // staff have completed/confirmed the booking. Cancelled bookings stay in the collection for history.
        [BsonElement("status")]
        public string Status { get; set; } = BookingStatuses.Confirmed;

        // The same status as an id into the BookingStatuses master collection (kept in step with Status)
        [BsonElement("statusId")]
        public long StatusId { get; set; } = BookingStatuses.ConfirmedId;

        // Set when the guest checks in (status becomes "checkedin")
        [BsonElement("checkedInAt")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
        [BsonIgnoreIfNull]
        public DateTime? CheckedInAt { get; set; }

        [BsonElement("checkedInBy")]
        [BsonIgnoreIfNull]
        public int? CheckedInBy { get; set; }

        // Set when the guest checks out (status becomes "checkedout")
        [BsonElement("checkedOutAt")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
        [BsonIgnoreIfNull]
        public DateTime? CheckedOutAt { get; set; }

        [BsonElement("checkedOutBy")]
        [BsonIgnoreIfNull]
        public int? CheckedOutBy { get; set; }

        [BsonElement("checkOutNotes")]
        [BsonIgnoreIfNull]
        public string? CheckOutNotes { get; set; }

        // What check-out changed about payment, so that undoing the check-out can reverse exactly that
        [BsonElement("checkOutPaymentAmount")]
        [BsonIgnoreIfNull]
        public double? CheckOutPaymentAmount { get; set; }

        [BsonElement("paymentStatusBeforeCheckOut")]
        [BsonIgnoreIfNull]
        public long? PaymentStatusBeforeCheckOut { get; set; }

        // When a guest leaves early the stay is shortened; this keeps the originally booked check-out date
        [BsonElement("scheduledCheckOutDate")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
        [BsonIgnoreIfNull]
        public DateTime? ScheduledCheckOutDate { get; set; }

        // Optional payment taken at check-in (and any more taken at check-out)
        [BsonElement("amountPaid")]
        [BsonIgnoreIfNull]
        public double? AmountPaid { get; set; }

        [BsonElement("paymentMethod")]
        [BsonIgnoreIfNull]
        public string? PaymentMethod { get; set; }

        // Set when the booking is cancelled
        [BsonElement("cancelledAt")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
        [BsonIgnoreIfNull]
        public DateTime? CancelledAt { get; set; }

        [BsonElement("cancelledBy")]
        [BsonIgnoreIfNull]
        public int? CancelledBy { get; set; }

        [BsonElement("cancellationReason")]
        [BsonIgnoreIfNull]
        public string? CancellationReason { get; set; }

        // One readable line per action on the booking (created, edited, checked in/out, undone, cancelled...), oldest first
        [BsonElement("log")]
        [BsonIgnoreIfNull]
        public List<string>? Log { get; set; }

        // Last modified timestamp
        [BsonElement("lastModified")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)] // Store as UTC
        public DateTime LastModified { get; set; }
    }
}
