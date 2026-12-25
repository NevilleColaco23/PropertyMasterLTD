using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.Common.MenuPermissions
{
    /// <summary>What a user may do on an app page: look at it (read) and change things on it (write).</summary>
    public sealed record PageAccess(bool CanView, bool CanEdit)
    {
        public static readonly PageAccess None = new(false, false);
        public static readonly PageAccess Full = new(true, true);
    }

    public interface IMenuPageAccess
    {
        /// <summary>The user's access to the page at the given route (the last part of its URL, e.g. "property-master").</summary>
        Task<PageAccess> ForUser(int userId, string route, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Access to a page comes from Menu Access Mapping: a MenuPermissions entry of the user that counts today
    /// (<see cref="MenuPermissionRule"/>) for the menu that opens the page, with AccessLevel "read" or "write". The menu is found by its path ending in the page's route,
    /// as a top-level menu (path) or a sub-item (subItems.subPath; sub-items follow their parent's permission), the
    /// same way GuestMasterAccess finds Guest Master. Always read from the database, never from what the client sends.
    /// </summary>
    public class MongoMenuPageAccess : IMenuPageAccess
    {
        private readonly IMongoDatabase _database;

        private readonly ISystemAdminStore? _admins;
        private readonly TimeProvider? _clock;

        public MongoMenuPageAccess(IMongoDatabase database, ISystemAdminStore? admins = null, TimeProvider? clock = null)
        {
            _database = database;
            _admins = admins;
            _clock = clock;
        }

        public async Task<PageAccess> ForUser(int userId, string route, CancellationToken cancellationToken = default)
        {
            if (userId <= 0 || string.IsNullOrWhiteSpace(route)) return PageAccess.None;
            var f = Builders<BsonDocument>.Filter;
            var pattern = new BsonRegularExpression(RoutePattern(route), "i");

            var menus = await _database.GetCollection<BsonDocument>(MongoCollections.MenuCollection)
                .Find(f.Or(f.Regex("path", pattern), f.Regex("subItems.subPath", pattern))).ToListAsync(cancellationToken);
            var permissions = await _database.GetCollection<BsonDocument>(MongoCollections.MenuPermissionsCollection)
                .Find(f.Eq("UserId", userId)).ToListAsync(cancellationToken);

            return Decide(menus, permissions, await MenuPermissionRule.AsOfAsync(_admins, _clock, userId, cancellationToken));
        }

        /// <summary>A menu path that ends with the route: "property-master", "/propertyLanding/property-master", ...</summary>
        public static string RoutePattern(string route) => "(^|/)" + Regex.Escape(route.Trim().Trim('/')) + "/?$";

        public static PageAccess Decide(IEnumerable<BsonDocument> menus, IEnumerable<BsonDocument> permissions, DateTime? asOfUtc)
        {
            var menuIds = menus.Where(m => m.Contains("_id") && m["_id"].IsNumeric).Select(m => m["_id"].ToInt64()).ToHashSet();
            var levels = permissions
                .Where(p => p.TryGetValue("MenuID", out var id) && id.IsNumeric && menuIds.Contains(id.ToInt64())
                            && MenuPermissionRule.Counts(p, asOfUtc))
                .Select(p => p.TryGetValue("AccessLevel", out var l) && l.IsString ? l.AsString.ToLowerInvariant() : "")
                .ToList();

            var canEdit = levels.Contains("write");
            var canView = canEdit || levels.Contains("read");
            return new PageAccess(canView, canEdit);
        }
    }
}
