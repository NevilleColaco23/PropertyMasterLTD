using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.RoomBlocks
{
    /// <summary>
    /// Overlap checks shared by block creation and the booking commands.
    /// Blocks live in their own collection (they are not bookings), so booking commands must ask here as well.
    /// Periods are half-open [start, end): a block ending on the day a stay starts does not conflict.
    /// </summary>
    public static class RoomBlockAvailability
    {
        public const string Removed = "removed";

        /// <summary>Returns the first active block overlapping the period for the room, or null.</summary>
        public static async Task<BsonDocument?> FindOverlappingBlockAsync(
            IMongoDatabase database, int propertyId, string roomNumber,
            DateTime start, DateTime end, CancellationToken cancellationToken)
        {
            var f = Builders<BsonDocument>.Filter;
            var filter = f.And(
                f.Eq("propertyId", propertyId),
                f.Eq("roomNumber", roomNumber),
                f.Ne("status", Removed),
                f.Lt("startDate", end),
                f.Gt("endDate", start));

            return await database.GetCollection<BsonDocument>(MongoCollections.RoomBlocksCollection)
                .Find(filter).FirstOrDefaultAsync(cancellationToken);
        }

        public static string Describe(BsonDocument block)
        {
            var reason = block.GetValue("reason", "").AsString;
            return string.IsNullOrWhiteSpace(reason) ? "blocked for maintenance" : $"blocked for maintenance ({reason})";
        }
    }
}
