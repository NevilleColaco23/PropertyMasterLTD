using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.Reports
{
    /// <summary>Which reports a user may open. Access is the user's Menu Access Mapping for each report's own menu.</summary>
    public interface IReportAccessService
    {
        /// <summary>Keys of the reports the user can open.</summary>
        Task<IReadOnlyList<string>> AllowedReportKeys(int userId, CancellationToken cancellationToken = default);

        Task<bool> CanView(int userId, string reportKey, CancellationToken cancellationToken = default);
    }

    public class ReportAccessService : IReportAccessService
    {
        private readonly IMongoDatabase _database;

        private readonly ISystemAdminStore? _admins;
        private readonly TimeProvider? _clock;

        public ReportAccessService(IMongoDatabase database, ISystemAdminStore? admins = null, TimeProvider? clock = null)
        {
            _database = database;
            _admins = admins;
            _clock = clock;
        }

        public async Task<IReadOnlyList<string>> AllowedReportKeys(int userId, CancellationToken cancellationToken = default)
        {
            var paths = ReportCalculators.Catalog.Keys.Select(ReportCalculators.MenuPath).ToList();

            var menus = await _database.GetCollection<BsonDocument>(MongoCollections.MenuCollection)
                .Find(Builders<BsonDocument>.Filter.In("path", paths)).ToListAsync(cancellationToken);

            var f = Builders<BsonDocument>.Filter;
            var permissions = await _database.GetCollection<BsonDocument>(MongoCollections.MenuPermissionsCollection)
                .Find(f.Or(f.Eq("UserId", userId), f.Eq("userId", userId))).ToListAsync(cancellationToken);

            return AllowedKeys(menus, permissions, await MenuPermissionRule.AsOfAsync(_admins, _clock, userId, cancellationToken));
        }

        public async Task<bool> CanView(int userId, string reportKey, CancellationToken cancellationToken = default) =>
            (await AllowedReportKeys(userId, cancellationToken)).Contains(reportKey);

        /// <summary>
        /// A report is allowed when its menu exists and the user has a permission on it that counts today and is not "hidden" —
        /// the same rule the navigation menu uses. A report with no menu document is closed to everyone.
        /// Documents may carry either the PascalCase or the older camelCase field names.
        /// </summary>
        public static IReadOnlyList<string> AllowedKeys(IEnumerable<BsonDocument> menus, IEnumerable<BsonDocument> userPermissions, DateTime? asOfUtc)
        {
            var openMenuIds = userPermissions
                .Where(p => MenuPermissionRule.Counts(p, asOfUtc) && !string.Equals(Text(p, "AccessLevel", "accessLevel"), "hidden", StringComparison.OrdinalIgnoreCase))
                .Select(p => Number(p, "MenuID", "menuId"))
                .Where(id => id != null)
                .ToHashSet();

            var keyByPath = ReportCalculators.Catalog.Keys.ToDictionary(ReportCalculators.MenuPath, k => k, StringComparer.OrdinalIgnoreCase);

            return menus
                .Where(m => m.TryGetValue("path", out var path) && path.IsString && keyByPath.ContainsKey(path.AsString)
                            && m.TryGetValue("_id", out var id) && id.IsNumeric && openMenuIds.Contains(id.ToInt64()))
                .Select(m => keyByPath[m["path"].AsString])
                .Distinct()
                .ToList();
        }

        private static string Text(BsonDocument d, params string[] names)
        {
            foreach (var n in names)
                if (d.TryGetValue(n, out var v) && v.IsString) return v.AsString;
            return "";
        }

        private static long? Number(BsonDocument d, params string[] names)
        {
            foreach (var n in names)
                if (d.TryGetValue(n, out var v) && v.IsNumeric) return v.ToInt64();
            return null;
        }
    }
}
