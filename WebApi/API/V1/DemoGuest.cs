using System.Security.Claims;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Application.Guests;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The guest demo: everyone who uses "Guest login" signs in as one shared account whose token carries
    /// role "Guest". That account may only change the demo property (GuestSettings:DemoPropertyId, default -1).
    /// </summary>
    public static class DemoGuest
    {
        public static bool IsDemoGuest(this ClaimsPrincipal? user) =>
            user?.Claims.Any(c => (c.Type == "role" || c.Type == ClaimTypes.Role) && c.Value == "Guest") == true;

        public static int DemoPropertyId(IConfiguration configuration) =>
            int.TryParse(configuration["GuestSettings:DemoPropertyId"], out var id) ? id : -1;
    }

    /// <summary>Finds which property a booking, room block or guest belongs to, for the guest demo checks.</summary>
    public interface IDemoWriteTargets
    {
        Task<int?> PropertyOfBookingAsync(string bookingId, CancellationToken ct);
        Task<int?> PropertyOfRoomBlockAsync(string blockId, CancellationToken ct);
        Task<bool> GuestBelongsToPropertyAsync(long guestId, int propertyId, CancellationToken ct);
    }

    public class MongoDemoWriteTargets : IDemoWriteTargets
    {
        private readonly IMongoDatabase _db;

        public MongoDemoWriteTargets(IMongoDatabase db) => _db = db;

        public Task<int?> PropertyOfBookingAsync(string bookingId, CancellationToken ct) =>
            PropertyIdOf(MongoCollections.BookingsCollection, "bookingId", bookingId, ct);

        public Task<int?> PropertyOfRoomBlockAsync(string blockId, CancellationToken ct) =>
            PropertyIdOf(MongoCollections.RoomBlocksCollection, "blockId", blockId, ct);

        // Same rule as Guest Master: the guest is tagged with the property or has a booking there
        public async Task<bool> GuestBelongsToPropertyAsync(long guestId, int propertyId, CancellationToken ct) =>
            await GuestScope.Find(_db, guestId, new[] { propertyId }, ct) != null;

        private async Task<int?> PropertyIdOf(string collection, string idField, string id, CancellationToken ct)
        {
            var doc = await _db.GetCollection<BsonDocument>(collection)
                .Find(Builders<BsonDocument>.Filter.Eq(idField, id))
                .Project(Builders<BsonDocument>.Projection.Include("propertyId"))
                .FirstOrDefaultAsync(ct);
            return doc != null && doc.TryGetValue("propertyId", out var p) && p.IsNumeric ? p.ToInt32() : null;
        }
    }
}
