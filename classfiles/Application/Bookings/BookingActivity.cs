using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.UserActivity.Services;

namespace PropertyMaster.Application.Bookings
{
    /// <summary>
    /// How a booking is named in the activity log. The booking id is a random code, so the guest's name and the room
    /// are what make it recognisable: "booking K7Q2M9XP4A (John Smith, Room 101)".
    /// </summary>
    public static class BookingActivity
    {
        public const string EntityType = "Booking";

        /// <summary>"booking ID (Guest, Room N)", leaving out whichever of guest and room isn't known.</summary>
        public static string Target(string bookingId, string? guestName, string? roomNumber)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(guestName)) parts.Add(guestName.Trim());
            if (!string.IsNullOrWhiteSpace(roomNumber)) parts.Add($"Room {roomNumber.Trim()}");
            return parts.Count == 0 ? $"booking {bookingId}" : $"booking {bookingId} ({string.Join(", ", parts)})";
        }

        /// <summary>"First Last" from a Guests document, or null when it has no name.</summary>
        public static string? GuestName(BsonDocument? guest)
        {
            if (guest == null) return null;
            string Text(string field) => guest.TryGetValue(field, out var v) && v.IsString ? v.AsString.Trim() : string.Empty;
            var name = $"{Text("firstName")} {Text("lastName")}".Trim();
            return name.Length == 0 ? null : name;
        }

        /// <summary>The booking's guest's name. Never throws: a failed lookup just leaves the name out.</summary>
        public static async Task<string?> GuestNameAsync(IMongoDatabase database, BsonDocument booking, CancellationToken cancellationToken)
        {
            try
            {
                if (!booking.TryGetValue("guestId", out var id) || !id.IsNumeric) return null;
                var guest = await database.GetCollection<BsonDocument>(MongoCollections.GuestsCollection)
                    .Find(Builders<BsonDocument>.Filter.Eq("guestId", BsonValue.Create(id.ToInt64())))
                    .FirstOrDefaultAsync(cancellationToken);
                return GuestName(guest);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Tells the activity log which booking this request acted on. Call it as soon as the booking is loaded, so a
        /// failed attempt is described too. Does nothing when there is no <paramref name="activity"/> (e.g. in tests).
        /// </summary>
        public static async Task DescribeAsync(
            ActivityDetails? activity, IMongoDatabase database, BsonDocument booking,
            string done, string attempted, CancellationToken cancellationToken)
        {
            if (activity == null) return;
            var bookingId = booking.TryGetValue("bookingId", out var b) && b.IsString ? b.AsString : string.Empty;
            var room = booking.TryGetValue("roomNumber", out var r) && !r.IsBsonNull ? r.ToString() : null;
            var guest = await GuestNameAsync(database, booking, cancellationToken);
            activity.Describe(done, attempted, EntityType, bookingId, Target(bookingId, guest, room));
        }
    }
}
