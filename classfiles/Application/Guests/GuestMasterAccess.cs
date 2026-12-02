using MongoDB.Bson;
using MongoDB.Driver;

namespace MyWarehouse.Application.Guests
{
    /// <summary>What a user may do on the Guest Master page, and for which properties.</summary>
    public sealed record GuestAccess(bool CanView, bool CanEdit, IReadOnlyList<int> PropertyIds)
    {
        public static readonly GuestAccess None = new(false, false, Array.Empty<int>());
    }

    public interface IGuestMasterAccess
    {
        Task<GuestAccess> ForUser(int userId, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Access comes from the Menu Access Mapping for the menu that holds Guest Master ("read" or "write") and the
    /// user's PropertyAccessList. Both are read from the database on each call, never from what the client sends.
    /// Guest Master is a sub-item of the "Guest" menu (sub-items follow their parent's permission); a top-level
    /// Guest Master menu from before that move still counts.
    /// </summary>
    public class GuestMasterAccess : IGuestMasterAccess
    {
        public const string MenuPath = "/propertyLanding/guest-master";

        private readonly IMongoDatabase _database;

        public GuestMasterAccess(IMongoDatabase database) => _database = database;

        public async Task<GuestAccess> ForUser(int userId, CancellationToken cancellationToken = default)
        {
            if (userId <= 0) return GuestAccess.None;
            var f = Builders<BsonDocument>.Filter;

            var menus = await _database.GetCollection<BsonDocument>(MongoCollections.MenuCollection)
                .Find(f.Or(f.Eq("path", MenuPath), f.Eq("subItems.subPath", MenuPath))).ToListAsync(cancellationToken);
            var permissions = await _database.GetCollection<BsonDocument>(MongoCollections.MenuPermissionsCollection)
                .Find(f.Eq("UserId", userId)).ToListAsync(cancellationToken);
            var user = await _database.GetCollection<BsonDocument>(MongoCollections.UsersCollection)
                .Find(f.Eq("_id", userId)).FirstOrDefaultAsync(cancellationToken);

            return Decide(menus, permissions, user);
        }

        public static GuestAccess Decide(IEnumerable<BsonDocument> menus, IEnumerable<BsonDocument> permissions, BsonDocument? user)
        {
            var menuIds = menus.Where(m => m["_id"].IsNumeric).Select(m => m["_id"].ToInt64()).ToHashSet();
            var levels = permissions
                .Where(p => p.TryGetValue("MenuID", out var id) && id.IsNumeric && menuIds.Contains(id.ToInt64())
                            && p.TryGetValue("isActive", out var on) && on.IsBoolean && on.AsBoolean)
                .Select(p => p.TryGetValue("AccessLevel", out var l) && l.IsString ? l.AsString.ToLowerInvariant() : "")
                .ToList();

            var canEdit = levels.Contains("write");
            var canView = canEdit || levels.Contains("read");
            if (!canView || user == null) return GuestAccess.None;

            var properties = user.TryGetValue("PropertyAccessList", out var list) && list.IsBsonArray
                ? list.AsBsonArray.OfType<BsonDocument>()
                    .Where(p => p.TryGetValue("IsActive", out var on) && on.IsBoolean && on.AsBoolean
                                && p.TryGetValue("Id", out var id) && id.IsNumeric)
                    .Select(p => p["Id"].ToInt32()).Distinct().ToList()
                : new List<int>();

            return new GuestAccess(true, canEdit, properties);
        }
    }

    /// <summary>
    /// A guest belongs to a property through a booking there, or by having been added there on the Guest Master page.
    /// </summary>
    public static class GuestScope
    {
        public static async Task<FilterDefinition<BsonDocument>> Filter(IMongoDatabase db, IReadOnlyList<int> propertyIds, CancellationToken ct)
        {
            var ids = await (await db.GetCollection<BsonDocument>(MongoCollections.BookingsCollection)
                .DistinctAsync<BsonValue>("guestId", Builders<BsonDocument>.Filter.In("propertyId", propertyIds), cancellationToken: ct)).ToListAsync(ct);
            var f = Builders<BsonDocument>.Filter;
            return f.And(f.Exists("guestId"), f.Or(f.In("guestId", ids.Where(i => i.IsNumeric)), f.In("propertyId", propertyIds)));
        }

        /// <summary>The guest, or null when there is none or it belongs only to properties the user can't see.</summary>
        public static async Task<BsonDocument?> Find(IMongoDatabase db, long guestId, IReadOnlyList<int> propertyIds, CancellationToken ct)
        {
            var f = Builders<BsonDocument>.Filter;
            var guest = await db.GetCollection<BsonDocument>(MongoCollections.GuestsCollection)
                .Find(f.Eq("guestId", guestId)).FirstOrDefaultAsync(ct);
            if (guest == null) return null;
            if (guest.TryGetValue("propertyId", out var p) && p.IsNumeric && propertyIds.Contains(p.ToInt32())) return guest;

            var hasBooking = await db.GetCollection<BsonDocument>(MongoCollections.BookingsCollection)
                .Find(f.And(f.Eq("guestId", guestId), f.In("propertyId", propertyIds))).AnyAsync(ct);
            return hasBooking ? guest : null;
        }
    }
}
