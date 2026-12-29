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
        /// The same rule as <see cref="Counts"/> as an expression that gives true or false for each document, for queries that show
        /// or count it. DataQueryAdminDataTests compares the two.
        /// </summary>
        /// <param name="datesDontApply">An expression that is true for a permission of a system admin (see <see cref="AsOfAsync"/>).</param>
        public static BsonValue CountsExpression(BsonValue datesDontApply, DateTime nowUtc)
        {
            static BsonDocument Op(string name, params BsonValue[] arguments) => new(name, new BsonArray(arguments));
            static BsonDocument IsBool(string name) => Op("$eq", new BsonDocument("$type", "$" + name), "bool");

            var active = Op("$cond", IsBool("isActive"), "$isActive", Op("$cond", IsBool("IsActive"), "$IsActive", false));
            BsonValue from = DateExpression("From", "from"), to = DateExpression("To", "to");
            // A blank date comes before every other one, so no start is not in the future. No end is a case of its own
            var inTime = Op("$and", Op("$lte", from, nowUtc), Op("$or", Op("$eq", to, BsonNull.Value), Op("$gte", to, nowUtc)));
            return Op("$cond", Op("$eq", active, true), Op("$or", datesDontApply, inTime), false);
        }

        /// <summary>The stored date, or blank when there is none: also for year 1, which is how an empty date is stored.</summary>
        public static BsonValue DateExpression(params string[] names)
        {
            static BsonDocument Op(string name, params BsonValue[] arguments) => new(name, new BsonArray(arguments));
            var stored = names.Reverse().Aggregate((BsonValue)BsonNull.Value,
                (rest, name) => Op("$cond", Op("$eq", new BsonDocument("$type", "$" + name), "date"), "$" + name, rest));
            return Op("$cond", Op("$gte", stored, FirstRealDate), stored, BsonNull.Value);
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
