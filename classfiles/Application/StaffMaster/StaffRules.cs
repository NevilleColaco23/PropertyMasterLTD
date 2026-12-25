using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.StaffMaster
{
    /// <summary>What a user may do on the Staff pages, and for which properties.</summary>
    /// <param name="CanEditLists">May change the shared Departments and Positions lists (the demo login may not).</param>
    public sealed record StaffAccess(bool CanView, bool CanEdit, bool CanEditLists, IReadOnlyList<int> PropertyIds)
    {
        public static readonly StaffAccess None = new(false, false, false, Array.Empty<int>());
    }

    public interface IStaffMasterAccess
    {
        Task<StaffAccess> ForUser(int userId, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Access comes from the Menu Access Mapping for the menu that holds Staff Master ("read" or "write") and the user's
    /// PropertyAccessList, both read from the database on each call. Staff Master, Departments and Positions are sub-items
    /// of the "Staff" menu, so they share its permission.
    /// </summary>
    public class StaffMasterAccess : IStaffMasterAccess
    {
        public const string MenuPath = "/propertyLanding/staff-master";

        private readonly IMongoDatabase _database;

        private readonly ISystemAdminStore? _admins;
        private readonly TimeProvider? _clock;

        public StaffMasterAccess(IMongoDatabase database, ISystemAdminStore? admins = null, TimeProvider? clock = null)
        {
            _database = database;
            _admins = admins;
            _clock = clock;
        }

        public async Task<StaffAccess> ForUser(int userId, CancellationToken cancellationToken = default)
        {
            if (userId <= 0) return StaffAccess.None;
            var f = Builders<BsonDocument>.Filter;

            var menus = await _database.GetCollection<BsonDocument>(MongoCollections.MenuCollection)
                .Find(f.Or(f.Eq("path", MenuPath), f.Eq("subItems.subPath", MenuPath))).ToListAsync(cancellationToken);
            var permissions = await _database.GetCollection<BsonDocument>(MongoCollections.MenuPermissionsCollection)
                .Find(f.Eq("UserId", userId)).ToListAsync(cancellationToken);
            var user = await _database.GetCollection<BsonDocument>(MongoCollections.UsersCollection)
                .Find(f.Eq("_id", userId)).FirstOrDefaultAsync(cancellationToken);

            // Same rule as Guest Master: a "read" or "write" permission on the menu, plus the user's active properties
            var access = GuestMasterAccess.Decide(menus, permissions, user,
                await MenuPermissionRule.AsOfAsync(_admins, _clock, userId, cancellationToken));
            return access.CanView ? new StaffAccess(true, access.CanEdit, access.CanEdit, access.PropertyIds) : StaffAccess.None;
        }
    }

    /// <summary>The two shared lists the staff form picks from.</summary>
    public enum StaffListKind
    {
        Departments,
        Positions
    }

    public static class StaffLists
    {
        public static string Collection(StaffListKind kind) =>
            kind == StaffListKind.Departments ? MongoCollections.DepartmentsCollection : MongoCollections.PositionsCollection;

        /// <summary>The field on a staff document that points at an entry of the list.</summary>
        public static string StaffField(StaffListKind kind) => kind == StaffListKind.Departments ? "departmentId" : "positionId";

        public static string Singular(StaffListKind kind) => kind == StaffListKind.Departments ? "department" : "position";

        public static bool TryParse(string? text, out StaffListKind kind)
        {
            switch ((text ?? "").ToLowerInvariant())
            {
                case "departments": kind = StaffListKind.Departments; return true;
                case "positions": kind = StaffListKind.Positions; return true;
                default: kind = default; return false;
            }
        }
    }

    /// <summary>The Staff Master rules, kept apart from the database so they can be tested.</summary>
    public static class StaffRules
    {
        public const string Active = "active";
        public const string Inactive = "inactive";

        /// <summary>Offered in the Shift box (with any other shift already in use); any text is allowed.</summary>
        public static readonly string[] DefaultShifts = { "Morning", "Afternoon", "Evening", "Night", "Split Shift", "On-Call", "Rotating" };

        /// <summary>Staff who work at any of the given properties.</summary>
        public static FilterDefinition<BsonDocument> Scope(IReadOnlyCollection<int> propertyIds)
        {
            var f = Builders<BsonDocument>.Filter;
            return f.AnyIn("propertyIds", propertyIds);
        }

        /// <summary>The search box and the department, position and status filters. Typed text is never a pattern.</summary>
        public static FilterDefinition<BsonDocument> ListFilter(string? search, int? departmentId, int? positionId, string? status)
        {
            var f = Builders<BsonDocument>.Filter;
            var parts = new List<FilterDefinition<BsonDocument>>();

            // Each word must match somewhere, so "zoe lee" finds first name Zoe + last name Lee
            foreach (var word in (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5))
            {
                var pattern = new BsonRegularExpression(Regex.Escape(word), "i");
                parts.Add(f.Or(new[] { "firstName", "lastName", "email", "phoneNumber" }.Select(name => f.Regex(name, pattern))));
            }
            if (departmentId is int d) parts.Add(f.Eq("departmentId", d));
            if (positionId is int p) parts.Add(f.Eq("positionId", p));
            if (status == Active) parts.Add(f.Ne("isActive", false));
            if (status == Inactive) parts.Add(f.Eq("isActive", false));

            return parts.Count == 0 ? f.Empty : f.And(parts);
        }

        /// <summary>
        /// The staff member's properties after an edit. The editor only changes the properties they have access to: the
        /// others stay as they are (the editor can't see them). At least one property must remain.
        /// </summary>
        public static List<int> MergeProperties(IEnumerable<int> current, IEnumerable<int> requested, IReadOnlyCollection<int> editorProperties)
        {
            var wanted = requested.Distinct().ToList();
            if (wanted.Any(id => !editorProperties.Contains(id)))
                throw new InputValidationException(("PropertyIds", "You can only assign staff to properties you have access to."));

            var result = current.Where(id => !editorProperties.Contains(id)).Concat(wanted).Distinct().OrderBy(id => id).ToList();
            if (result.Count == 0)
                throw new InputValidationException(("PropertyIds", "Choose at least one property."));
            return result;
        }

        /// <summary>
        /// A department or position chosen in the form: it must exist, and be active unless the staff member already has it
        /// (so an inactive entry isn't given to anyone new, but saving someone who still has it doesn't fail).
        /// </summary>
        public static void CheckListChoice(StaffListKind kind, int? chosenId, int? currentId, BsonDocument? entry)
        {
            if (chosenId is null) return;
            var label = StaffLists.Singular(kind);
            var field = kind == StaffListKind.Departments ? "DepartmentId" : "PositionId";
            if (entry == null)
                throw new InputValidationException((field, $"That {label} no longer exists. Choose another."));
            var active = !entry.TryGetValue("isActive", out var on) || !on.IsBoolean || on.AsBoolean;
            if (!active && chosenId != currentId)
                throw new InputValidationException((field, $"That {label} is no longer in use. Choose another."));
        }
    }

    public static class StaffLogin
    {
        /// <summary>
        /// A login (app user) chosen for a staff member: it must exist, not belong to another staff member, and have active
        /// access to at least one property the person works at (otherwise they couldn't use that property's Team Feed).
        /// </summary>
        /// <param name="linkedTo">The name of another staff member already linked to this login, if any.</param>
        public static void Check(int userId, BsonDocument? user, IReadOnlyCollection<int> staffProperties, string? linkedTo)
        {
            if (user == null)
                throw new InputValidationException(("UserId", "That login no longer exists. Choose another."));
            if (linkedTo != null)
                throw new InputValidationException(("UserId", $"That login is already linked to {linkedTo}."));
            if (!Common.PropertyAccess.UserPropertyAccess.PropertyIdsOf(user).Any(staffProperties.Contains))
                throw new InputValidationException(("UserId", "That login has no access to any property this person works at."));
        }
    }

    /// <summary>Reads staff documents tolerantly: seeded staff have missing or differently typed fields.</summary>
    internal static class StaffDoc
    {
        public static string Text(BsonDocument d, string name) =>
            d.TryGetValue(name, out var v) && !v.IsBsonNull ? v.ToString() ?? "" : "";

        public static long Long(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsNumeric ? v.ToInt64() : 0;

        /// <summary>The staff id: the staffId field, or the numeric _id when a document has no staffId.</summary>
        public static long Id(BsonDocument d) => Long(d, "staffId") is var id && id > 0 ? id : Long(d, "_id");

        public static int? Int(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsNumeric ? v.ToInt32() : null;

        public static DateTime? Date(BsonDocument d, string name) =>
            d.TryGetValue(name, out var v) && v.IsValidDateTime ? v.ToUniversalTime() : null;

        public static string FullName(BsonDocument d) => $"{Text(d, "firstName")} {Text(d, "lastName")}".Trim();

        public static bool IsActive(BsonDocument d) => !d.TryGetValue("isActive", out var v) || !v.IsBoolean || v.AsBoolean;

        public static List<int> PropertyIds(BsonDocument d) =>
            d.TryGetValue("propertyIds", out var v) && v.IsBsonArray
                ? v.AsBsonArray.Where(x => x.IsNumeric).Select(x => x.ToInt32()).Distinct().ToList()
                : new List<int>();
    }
}
