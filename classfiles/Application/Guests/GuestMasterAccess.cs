using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.Common.PropertyAccess;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.Guests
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

        private readonly ISystemAdminStore? _admins;
        private readonly TimeProvider? _clock;

        public GuestMasterAccess(IMongoDatabase database, ISystemAdminStore? admins = null, TimeProvider? clock = null)
        {
            _database = database;
            _admins = admins;
            _clock = clock;
        }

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

            return Decide(menus, permissions, user, await MenuPermissionRule.AsOfAsync(_admins, _clock, userId, cancellationToken));
        }

        public static GuestAccess Decide(IEnumerable<BsonDocument> menus, IEnumerable<BsonDocument> permissions, BsonDocument? user,
            DateTime? asOfUtc)
        {
            var menuIds = menus.Where(m => m["_id"].IsNumeric).Select(m => m["_id"].ToInt64()).ToHashSet();
            var levels = permissions
                .Where(p => p.TryGetValue("MenuID", out var id) && id.IsNumeric && menuIds.Contains(id.ToInt64())
                            && MenuPermissionRule.Counts(p, asOfUtc))
                .Select(p => p.TryGetValue("AccessLevel", out var l) && l.IsString ? l.AsString.ToLowerInvariant() : "")
                .ToList();

            var canEdit = levels.Contains("write");
            var canView = canEdit || levels.Contains("read");
            if (!canView || user == null) return GuestAccess.None;

            return new GuestAccess(true, canEdit, UserPropertyAccess.PropertyIdsOf(user));
        }
    }

    /// <summary>
    /// Every guest belongs to exactly one property: the propertyId on the guest document. A guest is only ever shown
    /// for, or attached to a booking of, that property.
    /// </summary>
    public static class GuestScope
    {
        /// <summary>Guests of the given properties.</summary>
        public static FilterDefinition<BsonDocument> Filter(IReadOnlyList<int> propertyIds)
        {
            var f = Builders<BsonDocument>.Filter;
            return f.And(f.Exists("guestId"), f.In("propertyId", propertyIds));
        }

        /// <summary>The guest, or null when there is none or it belongs to a property not in the list.</summary>
        public static async Task<BsonDocument?> Find(IMongoDatabase db, long guestId, IReadOnlyList<int> propertyIds, CancellationToken ct)
        {
            var guest = await db.GetCollection<BsonDocument>(MongoCollections.GuestsCollection)
                .Find(Builders<BsonDocument>.Filter.Eq("guestId", guestId)).FirstOrDefaultAsync(ct);
            return guest != null && BelongsTo(guest, propertyIds) ? guest : null;
        }

        public static bool BelongsTo(BsonDocument guest, IReadOnlyList<int> propertyIds) =>
            guest.TryGetValue("propertyId", out var p) && p.IsNumeric && propertyIds.Contains(p.ToInt32());
    }
}
