using MongoDB.Bson;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.Common.MenuPermissions
{
    public enum MenuPermissionState { Counts, SwitchedOff, NotStarted, Expired }

    /// <summary>
    /// The one rule for whether a menu permission counts: it is active, From is not in the future and To is not in the
    /// past (UTC). A missing date means no limit; so does year 1, which is how an empty date is stored.
    /// Everything that reads MenuPermissions to decide access uses it; only the Menu Access Mapping screen lists every row.
    /// </summary>
    public static class MenuPermissionRule
    {
        /// <param name="asOfUtc">The time to check the dates against; null when the dates don't apply (see <see cref="AsOfAsync"/>).</param>
        public static MenuPermissionState StateOf(bool active, DateTime? from, DateTime? to, DateTime? asOfUtc)
        {
            if (!active) return MenuPermissionState.SwitchedOff;
            if (asOfUtc is not DateTime now) return MenuPermissionState.Counts;
            if (IsSet(from) && from > now) return MenuPermissionState.NotStarted;
            if (IsSet(to) && to < now) return MenuPermissionState.Expired;
            return MenuPermissionState.Counts;
        }

        /// <summary>The rule on a stored document (current or older camelCase field names).</summary>
        public static bool Counts(BsonDocument permission, DateTime? asOfUtc) =>
            StateOf(IsActive(permission), Date(permission, "From", "from"), Date(permission, "To", "to"), asOfUtc) == MenuPermissionState.Counts;

        /// <summary>The same rule as a $match, for queries that filter in the database.</summary>
        public static BsonDocument Match(DateTime? asOfUtc)
        {
            var match = new BsonDocument("isActive", true);
            if (asOfUtc is DateTime now)
                match.Add("$nor", new BsonArray
                {
                    new BsonDocument("From", new BsonDocument("$gt", now)),
                    new BsonDocument("To", new BsonDocument { { "$lt", now }, { "$gte", FirstRealDate } })
                });
            return match;
        }

        /// <summary>
        /// The time to check a user's permissions against: now, or null for a system admin, whose access doesn't end
        /// with a permission's dates (so an admin can't be locked out of the screens that extend them).
        /// </summary>
        public static async Task<DateTime?> AsOfAsync(ISystemAdminStore? admins, TimeProvider? clock, int userId, CancellationToken ct) =>
            admins != null && await admins.IsSystemAdminAsync(userId, ct) ? null : (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

        public static DateTime? Date(BsonDocument permission, params string[] names)
        {
            foreach (var name in names)
                if (permission.TryGetValue(name, out var value) && value.IsValidDateTime) return value.ToUniversalTime();
            return null;
        }

        private static readonly DateTime FirstRealDate = new(2, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private static bool IsSet(DateTime? date) => date >= FirstRealDate;

        private static bool IsActive(BsonDocument permission)
        {
            foreach (var name in new[] { "isActive", "IsActive" })
                if (permission.TryGetValue(name, out var value) && value.IsBoolean) return value.AsBoolean;
            return false;
        }
    }
}
