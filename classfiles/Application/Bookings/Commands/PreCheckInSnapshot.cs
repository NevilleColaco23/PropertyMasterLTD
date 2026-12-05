using MongoDB.Bson;

namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>
    /// What a check-in overwrites on the booking, remembered at check-in so an undo can put it back exactly:
    /// restore the value that was there, or remove the field when it wasn't there before.
    /// </summary>
    public static class PreCheckInSnapshot
    {
        /// <summary>The booking field that holds the snapshot while the guest is checked in.</summary>
        public const string Field = "preCheckIn";

        /// <summary>The booking fields a check-in writes.</summary>
        public static readonly string[] Fields =
        {
            "numberOfGuests", "totalPrice", "paymentStatusId", "bookingSourceId",
            "specialRequests", "isConfirmed", "amountPaid", "paymentMethod"
        };

        /// <summary>Copies the current value of each of those fields that exists on the booking.</summary>
        public static BsonDocument Capture(BsonDocument booking)
        {
            var snapshot = new BsonDocument();
            foreach (var field in Fields)
                if (booking.TryGetValue(field, out var value) && !value.IsBsonNull)
                    snapshot[field] = value;
            return snapshot;
        }

        /// <summary>For each field: the value to put back, or null meaning "remove the field".</summary>
        public static Dictionary<string, BsonValue?> Restore(BsonDocument snapshot)
        {
            var result = new Dictionary<string, BsonValue?>();
            foreach (var field in Fields)
                result[field] = snapshot.TryGetValue(field, out var value) ? value : null;
            return result;
        }
    }
}
