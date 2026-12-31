using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Domain.Bookings;

namespace PropertyMaster.Application.RoomBlocks
{
    /// <summary>The rooms that are booked or blocked on at least one night of a stay, by property and room code.</summary>
    public sealed class TakenRooms
    {
        private readonly Dictionary<int, HashSet<string>> _booked;
        private readonly Dictionary<int, HashSet<string>> _blocked;

        internal TakenRooms(Dictionary<int, HashSet<string>> booked, Dictionary<int, HashSet<string>> blocked) => (_booked, _blocked) = (booked, blocked);

        public bool IsBooked(int propertyId, string roomCode) => Has(_booked, propertyId, roomCode);
        public bool IsBlocked(int propertyId, string roomCode) => Has(_blocked, propertyId, roomCode);
        public bool IsFree(int propertyId, string roomCode) => !IsBooked(propertyId, roomCode) && !IsBlocked(propertyId, roomCode);

        private static bool Has(Dictionary<int, HashSet<string>> rooms, int propertyId, string roomCode) =>
            rooms.TryGetValue(propertyId, out var codes) && codes.Contains(roomCode);
    }

    /// <summary>
    /// When a room is free: the one place for the rules that the availability search, the Query Builder and creating a
    /// booking share. Stays and blocks are [start, end): the day of check-out is free. Room codes repeat across
    /// properties, so a room is always its property and its code together. Upper and lower case of a code are the same,
    /// spaces are not left out.
    /// </summary>
    public static class RoomAvailability
    {
        /// <summary>
        /// Bookings that take a night of the stay. Only the exact status "cancelled" frees the room: "canceled",
        /// "Cancelled" or no status at all still take it.
        /// </summary>
        public static FilterDefinition<T> Booked<T>(DateTime checkIn, DateTime checkOut)
        {
            var f = Builders<T>.Filter;
            return f.And(f.Ne("status", BookingStatuses.Cancelled), f.Lt("checkInDate", checkOut), f.Gt("checkOutDate", checkIn));
        }

        /// <summary>Blocks that take a night of the stay: all but the removed ones.</summary>
        public static FilterDefinition<BsonDocument> Blocked(DateTime checkIn, DateTime checkOut)
        {
            var f = Builders<BsonDocument>.Filter;
            return f.And(f.Ne("status", RoomBlockAvailability.Removed), f.Lt("startDate", checkOut), f.Gt("endDate", checkIn));
        }

        /// <summary>Rooms that can be free at all: not deleted, and not switched off.</summary>
        public static FilterDefinition<BsonDocument> InUse(IEnumerable<int> propertyIds)
        {
            var f = Builders<BsonDocument>.Filter;
            return f.And(f.In("PropertyId", propertyIds), f.Ne("IsDeleted", true), f.Ne("Active", false));
        }

        /// <summary>The code of a document of the Room collection. Empty: the room cannot be booked, so it is neither free nor taken.</summary>
        public static string CodeOf(BsonDocument room) => room.TryGetValue("RoomCode", out var code) && code.IsString ? code.AsString : "";

        /// <summary>
        /// Reads which rooms of these properties are taken: only the property and the room of a booking or block leave the
        /// database, nothing about a guest.
        /// </summary>
        /// <param name="timeLeft">Asked before each read; it can throw when the time is used up. Null: no limit.</param>
        public static async Task<TakenRooms> ReadTakenAsync(IMongoDatabase database, IReadOnlyCollection<int> propertyIds,
            DateTime checkIn, DateTime checkOut, Func<TimeSpan>? timeLeft = null, CancellationToken ct = default) => new(
                await RoomsOf(database, MongoCollections.BookingsCollection, propertyIds, Booked<BsonDocument>(checkIn, checkOut), timeLeft, ct),
                await RoomsOf(database, MongoCollections.RoomBlocksCollection, propertyIds, Blocked(checkIn, checkOut), timeLeft, ct));

        private static async Task<Dictionary<int, HashSet<string>>> RoomsOf(IMongoDatabase database, string collection, IReadOnlyCollection<int> propertyIds,
            FilterDefinition<BsonDocument> taken, Func<TimeSpan>? timeLeft, CancellationToken ct)
        {
            var options = new FindOptions<BsonDocument>
            {
                Projection = new BsonDocument { { "_id", 0 }, { "propertyId", 1 }, { "roomNumber", 1 } }, MaxTime = timeLeft?.Invoke()
            };
            var filter = Builders<BsonDocument>.Filter.And(Builders<BsonDocument>.Filter.In("propertyId", propertyIds), taken);
            using var cursor = await database.GetCollection<BsonDocument>(collection).FindAsync(filter, options, ct);

            var rooms = new Dictionary<int, HashSet<string>>();
            foreach (var document in await cursor.ToListAsync(ct))
            {
                var propertyId = document["propertyId"].ToInt32();
                if (!rooms.TryGetValue(propertyId, out var codes)) rooms[propertyId] = codes = new(StringComparer.OrdinalIgnoreCase);
                codes.Add(document.GetValue("roomNumber", "").ToString()!);
            }
            return rooms;
        }
    }
}
