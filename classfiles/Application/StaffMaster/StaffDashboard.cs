using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.StaffMaster
{
    // ---------- Staff dashboard widgets (Staff by Shift, Team Overview, New Starters) ----------

    /// <summary>One person as the staff widgets show them.</summary>
    public sealed record StaffDashboardPerson(long StaffId, string Name, string Position, string Department, string Shift, DateTime? HireDate);

    /// <summary>Active staff on one shift. Shift "" means no shift is set.</summary>
    public sealed record StaffShiftGroup(string Shift, int Count, List<StaffDashboardPerson> People);

    /// <summary>Active staff in one department ("" = no department), and how many of them have no shift.</summary>
    public sealed record StaffDepartmentCount(string Department, int Count, int WithoutShift);

    /// <param name="NewStarters">Active staff hired in the last <see cref="StaffDashboardBuilder.NewStarterDays"/> days or due to start, newest first.</param>
    public sealed record StaffDashboard(int Active, int Inactive, List<StaffShiftGroup> Shifts, List<StaffDepartmentCount> Departments,
        List<StaffDashboardPerson> NewStarters);

    /// <summary>The staff widgets' data for the given access (the user's own properties, already narrowed to the selected ones).</summary>
    public sealed record GetStaffDashboardQuery(StaffAccess Access) : IRequest<StaffDashboard>;

    /// <summary>Builds the widgets' data from staff documents; kept apart from the database so it can be tested.</summary>
    public static class StaffDashboardBuilder
    {
        public const int NewStarterDays = 90;
        public const int MaxNewStarters = 20;

        public static StaffDashboard Build(IEnumerable<BsonDocument> staff, IReadOnlyDictionary<int, string> departments,
            IReadOnlyDictionary<int, string> positions, DateTime today)
        {
            var all = staff.ToList();
            var active = all.Where(StaffDoc.IsActive).Select(d => Person(d, departments, positions))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

            // The usual shifts in their natural order, then any other shift name alphabetically, then "no shift" last
            int Rank(string shift)
            {
                if (shift.Length == 0) return int.MaxValue;
                var i = Array.FindIndex(StaffRules.DefaultShifts, s => string.Equals(s, shift, StringComparison.OrdinalIgnoreCase));
                return i >= 0 ? i : StaffRules.DefaultShifts.Length;
            }
            var shifts = active
                .GroupBy(p => p.Shift, StringComparer.OrdinalIgnoreCase)
                .Select(g => new StaffShiftGroup(g.First().Shift, g.Count(), g.ToList()))
                .OrderBy(g => Rank(g.Shift)).ThenBy(g => g.Shift, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var byDepartment = active
                .GroupBy(p => p.Department, StringComparer.OrdinalIgnoreCase)
                .Select(g => new StaffDepartmentCount(g.First().Department, g.Count(), g.Count(p => p.Shift.Length == 0)))
                .OrderBy(d => d.Department.Length == 0).ThenByDescending(d => d.Count).ThenBy(d => d.Department, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var since = today.Date.AddDays(-NewStarterDays);
            var newStarters = active.Where(p => p.HireDate is DateTime h && h >= since)
                .OrderByDescending(p => p.HireDate).Take(MaxNewStarters).ToList();

            return new StaffDashboard(active.Count, all.Count - active.Count, shifts, byDepartment, newStarters);
        }

        private static StaffDashboardPerson Person(BsonDocument d, IReadOnlyDictionary<int, string> departments, IReadOnlyDictionary<int, string> positions) =>
            new(StaffDoc.Id(d), StaffDoc.FullName(d) is { Length: > 0 } name ? name : "(no name)",
                StaffDoc.Int(d, "positionId") is int p ? positions.GetValueOrDefault(p, "") : "",
                StaffDoc.Int(d, "departmentId") is int dep ? departments.GetValueOrDefault(dep, "") : "",
                StaffDoc.Text(d, "shift").Trim(), StaffDoc.Date(d, "hireDate"));
    }

    public class GetStaffDashboardQueryHandler : IRequestHandler<GetStaffDashboardQuery, StaffDashboard>
    {
        private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
        private readonly IMongoDatabase _db;

        public GetStaffDashboardQueryHandler(IMongoDatabase db) => _db = db;

        public async Task<StaffDashboard> Handle(GetStaffDashboardQuery r, CancellationToken ct)
        {
            if (!r.Access.CanView || r.Access.PropertyIds.Count == 0)
                return StaffDashboardBuilder.Build(Array.Empty<BsonDocument>(), new Dictionary<int, string>(), new Dictionary<int, string>(), DateTime.UtcNow);

            // Only the fields the widgets show: no emails or phone numbers
            var projection = Builders<BsonDocument>.Projection
                .Include("staffId").Include("firstName").Include("lastName").Include("departmentId").Include("positionId")
                .Include("shift").Include("isActive").Include("hireDate");
            var staff = await _db.GetCollection<BsonDocument>(MongoCollections.StaffCollection)
                .Find(StaffRules.Scope(r.Access.PropertyIds)).Project(projection).ToListAsync(ct);

            async Task<Dictionary<int, string>> Names(StaffListKind kind) =>
                (await _db.GetCollection<BsonDocument>(StaffLists.Collection(kind)).Find(F.Empty).ToListAsync(ct))
                    .Where(d => d["_id"].IsNumeric).ToDictionary(d => d["_id"].ToInt32(), d => StaffDoc.Text(d, "name"));

            return StaffDashboardBuilder.Build(staff, await Names(StaffListKind.Departments), await Names(StaffListKind.Positions), DateTime.UtcNow);
        }
    }
}
