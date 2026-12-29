using MongoDB.Bson;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>The MongoDB expressions behind the data of the system admins: users, menu access and activity.</summary>
    internal static class AdminExpressions
    {
        private static BsonDocument Op(string name, BsonValue argument) => new(name, argument);
        private static BsonDocument Op(string name, params BsonValue[] arguments) => new(name, new BsonArray(arguments));
        private static BsonDocument Cond(BsonValue test, BsonValue yes, BsonValue no) => Op("$cond", test, yes, no);

        /// <summary>A list as it is: a name in it may start with "$".</summary>
        private static BsonDocument Literal(IEnumerable<BsonValue> values) => Op("$literal", (BsonValue)new BsonArray(values));

        private static BsonDocument IsOneOf(BsonValue value, IEnumerable<int> ids) => Op("$in", value, Literal(ids.Select(id => (BsonValue)id)));

        /// <summary>The name that belongs to the key; blank when there is none.</summary>
        private static BsonDocument NameOf(BsonValue key, IReadOnlyCollection<(BsonValue Key, string Name)> names)
        {
            var at = Op("$indexOfArray", Literal(names.Select(n => n.Key)), key);
            return Cond(Op("$gte", at, 0), Op("$arrayElemAt", Literal(names.Select(n => (BsonValue)n.Name)), at), BsonNull.Value);
        }

        // ----- Users -----

        /// <summary>The ids of the hotels a user may work with now, as UserPropertyAccess reads them.</summary>
        public static BsonValue ActiveHotels(string list)
        {
            var entries = Cond(Op("$isArray", "$" + list), "$" + list, new BsonArray());
            var active = Op("$filter", new BsonDocument { { "input", entries }, { "as", "entry" }, { "cond", Op("$eq", "$$entry.IsActive", true) } });
            return Op("$map", new BsonDocument { { "input", active }, { "as", "entry" }, { "in", "$$entry.Id" } });
        }

        public static BsonValue IsAmong(string idField, IEnumerable<int> ids) => IsOneOf("$" + idField, ids);

        // ----- Menu access -----

        // The names older documents use too, as in UserAccessReport
        private static readonly string[] UserIdNames = { "UserId", "userId" };
        private static readonly string[] MenuIdNames = { "MenuID", "MenuId", "menuId" };

        private static BsonValue FirstNumber(string[] names) =>
            names.Reverse().Aggregate((BsonValue)BsonNull.Value, (rest, name) => Cond(Op("$isNumber", "$" + name), "$" + name, rest));

        public static BsonValue PermissionUser(AdminLists lists) =>
            NameOf(FirstNumber(UserIdNames), lists.Accounts.Select(a => ((BsonValue)a.Id, a.UserName)).ToList());

        public static BsonValue PermissionMenu(AdminLists lists) =>
            NameOf(FirstNumber(MenuIdNames), lists.Menus.Select(m => ((BsonValue)m.Key, m.Value)).ToList());

        /// <summary>Only permissions of a user and a menu that still exist, as the User Access Report.</summary>
        public static BsonDocument KnownPermissions(AdminLists lists) => new("$expr", Op("$and",
            IsOneOf(FirstNumber(UserIdNames), lists.Accounts.Select(a => a.Id)), IsOneOf(FirstNumber(MenuIdNames), lists.Menus.Keys)));

        /// <summary>Anything other than write or hidden opens the menu read-only, as in the app.</summary>
        public static BsonValue AccessLevel()
        {
            var level = Op("$toLower", Op("$trim", new BsonDocument("input", DataExpressions.Text("AccessLevel", "accessLevel"))));
            return Cond(Op("$in", level, new BsonArray { UserAccessReport.AccessLevels.Write, UserAccessReport.AccessLevels.Hidden }), level, UserAccessReport.AccessLevels.Read);
        }

        public static BsonValue CountsToday(AdminLists lists) =>
            MenuPermissionRule.CountsExpression(IsOneOf(FirstNumber(UserIdNames), lists.SystemAdmins), lists.Now);

        // ----- Activity -----

        public const string FailedSignIn = "Failed sign-in";

        /// <summary>The kind of record a sign-in makes (LogCreate("User Session") in AccountController).</summary>
        private const string SignInRecord = "User Session";

        private static BsonDocument IsSignIn() => Op("$or",
            Op("$eq", "$EntityType", SignInRecord), Op("$eq", "$ActivityType", nameof(ActivityType.Login)));

        private static BsonDocument Failed() => Op("$eq", "$IsSuccess", false);

        /// <summary>
        /// Who did it. Without a signed-in user, and in every failed sign-in, the stored name is what somebody typed. That
        /// can be a password in the wrong box, so then only an account that has exactly this name or email address is
        /// shown, by its own name, and anything else is blank.
        /// </summary>
        public static BsonValue ActivityUser(AdminLists lists) =>
            Cond(Op("$and", IsSignedIn(), Op("$not", Op("$and", IsSignIn(), Failed()))), DataExpressions.Text("Username"), AccountOfTypedName(lists));

        /// <summary>
        /// The message, without anything typed in a sign-in: a failed one only says so. Another record without a signed-in
        /// user keeps its message only when it worked and its user is an existing account. Messages that a browser wrote
        /// (older records) stay blank.
        /// </summary>
        public static BsonValue ActivityMessage(AdminLists lists) =>
            Cond(Op("$and", IsSignIn(), Failed()), FailedSignIn,
                Cond(Op("$eq", "$Origin", "Client"), BsonNull.Value,
                    Cond(IsSignedIn(), DataExpressions.Text("DisplayMessage"),
                        Cond(Op("$or", Failed(), Op("$eq", AccountOfTypedName(lists), BsonNull.Value)), BsonNull.Value, DataExpressions.Text("DisplayMessage")))));

        private static BsonDocument IsSignedIn() => Op("$gt", Cond(Op("$isNumber", "$UserId"), "$UserId", 0), 0);

        private static BsonDocument AccountOfTypedName(AdminLists lists)
        {
            var names = lists.Accounts.Select(a => (Typed: a.UserName, a.UserName))
                .Concat(lists.Accounts.Where(a => a.Email != null).Select(a => (Typed: a.Email!, a.UserName)))
                .Select(a => (Key: Lower(a.Typed.Trim()), Name: a.UserName)).Where(a => a.Key.Length > 0)
                .DistinctBy(a => a.Key).Select(a => ((BsonValue)a.Key, a.Name)).ToList();
            return NameOf(Op("$toLower", Op("$trim", new BsonDocument("input", DataExpressions.Text("Username")))), names);
        }

        /// <summary>As $toLower: only A to Z change.</summary>
        private static string Lower(string text) => string.Concat(text.Select(c => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c));

        /// <summary>The kinds of action, as the filter of the Access Report has them.</summary>
        public static IReadOnlyList<DataChoice> Actions { get; } = Enum.GetNames<ActivityType>()
            .Select(name => new DataChoice(char.ToLowerInvariant(name[0]) + name[1..], Words(name), name)).OrderBy(c => c.Label, StringComparer.Ordinal).ToList();

        public static BsonValue Action() => Cond(Op("$in", "$ActivityType", new BsonArray(Actions.Select(a => a.Value))), "$ActivityType", nameof(ActivityType.Other));

        /// <summary>"StatusChange" as "Status change".</summary>
        private static string Words(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));

        /// <summary>The hotel, when it is one of the known ones.</summary>
        public static BsonValue Hotel(AdminLists lists) => Cond(IsOneOf("$PropertyId", lists.Hotels.Keys), "$PropertyId", BsonNull.Value);
    }
}
