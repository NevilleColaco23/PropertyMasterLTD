using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Dashboard.Queries
{
    /// <summary>
    /// Shared Mongo filters for the dashboard widgets.
    /// Bookings are stored camelCase (checkInDate, bookingDate, isConfirmed ...) and have no
    /// "Status" or "CreatedAt" field, so the widgets must not filter on those.
    /// </summary>
    internal static class BookingWidgetFilters
    {
        private static readonly string[] CancelledValues = { "cancelled", "Cancelled", "canceled", "Canceled" };

        /// <summary>Excludes cancelled bookings; bookings with no status field are kept.</summary>
        public static FilterDefinition<BsonDocument> NotCancelled() =>
            Builders<BsonDocument>.Filter.And(
                Builders<BsonDocument>.Filter.Nin("status", CancelledValues),
                Builders<BsonDocument>.Filter.Nin("Status", CancelledValues));

        /// <summary>Booking was made in [start, end). Uses bookingDate, falling back to createdDate (older seed data).</summary>
        public static FilterDefinition<BsonDocument> MadeBetween(DateTime start, DateTime end)
        {
            var f = Builders<BsonDocument>.Filter;
            return f.Or(
                f.And(f.Gte("bookingDate", start), f.Lt("bookingDate", end)),
                f.And(f.Gte("createdDate", start), f.Lt("createdDate", end)));
        }

        /// <summary>The date the booking was made, from bookingDate or createdDate.</summary>
        public static DateTime MadeOn(BsonDocument doc)
        {
            foreach (var field in new[] { "bookingDate", "createdDate" })
            {
                if (doc.TryGetValue(field, out var v) && v.IsValidDateTime)
                    return v.ToUniversalTime();
            }
            return DateTime.UtcNow;
        }
    }
}
