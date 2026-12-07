using MongoDB.Bson;
using PropertyMaster.Application.StaffMaster;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class StaffDashboardTests
    {
        private static readonly DateTime Today = new(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc);
        private static readonly Dictionary<int, string> Departments = new() { [1] = "Front Office", [2] = "Housekeeping" };
        private static readonly Dictionary<int, string> Positions = new() { [10] = "Receptionist", [11] = "Room Attendant" };

        private static BsonDocument Staff(long id, string first, string shift = "", int? dep = null, int? pos = null,
            bool active = true, DateTime? hired = null)
        {
            var d = new BsonDocument { { "staffId", id }, { "firstName", first }, { "lastName", "" }, { "shift", shift }, { "isActive", active } };
            if (dep is int dv) d["departmentId"] = dv;
            if (pos is int pv) d["positionId"] = pv;
            if (hired is DateTime h) d["hireDate"] = h;
            return d;
        }

        [Fact]
        public void Shifts_AreInTheUsualOrder_ThenOtherNames_ThenNoShiftLast_AndOnlyActiveStaffCount()
        {
            var result = StaffDashboardBuilder.Build(new[]
            {
                Staff(1, "Nia", "Night"), Staff(2, "Mo", "morning"), Staff(3, "Ann", "Morning"),
                Staff(4, "Zed"), Staff(5, "Kai", "Weekend"), Staff(6, "Old", "Morning", active: false)
            }, Departments, Positions, Today);

            // "morning" and "Morning" are one group, labelled as the first person (by name) wrote it
            Assert.Equal(new[] { "Morning", "Night", "Weekend", "" }, result.Shifts.Select(s => s.Shift).ToArray());
            Assert.Equal(new[] { 2, 1, 1, 1 }, result.Shifts.Select(s => s.Count).ToArray());
            Assert.Equal(new[] { "Ann", "Mo" }, result.Shifts[0].People.Select(p => p.Name).ToArray());   // case-insensitive group, sorted by name
            Assert.Equal(5, result.Active);
            Assert.Equal(1, result.Inactive);
        }

        [Fact]
        public void Departments_AreLargestFirst_WithNamesResolved_AndNoDepartmentLast()
        {
            var result = StaffDashboardBuilder.Build(new[]
            {
                Staff(1, "A", "Morning", dep: 2, pos: 11), Staff(2, "B", "", dep: 2), Staff(3, "C", "Night", dep: 1, pos: 10), Staff(4, "D")
            }, Departments, Positions, Today);

            Assert.Equal(new[] { "Housekeeping", "Front Office", "" }, result.Departments.Select(d => d.Department).ToArray());
            Assert.Equal(1, result.Departments[0].WithoutShift);
            Assert.Equal("Receptionist", result.Shifts.Single(s => s.Shift == "Night").People[0].Position);
        }

        [Fact]
        public void NewStarters_AreActiveStaffHiredInTheLast90Days_OrDueToStart_NewestFirst()
        {
            var result = StaffDashboardBuilder.Build(new[]
            {
                Staff(1, "Recent", hired: Today.AddDays(-10)),
                Staff(2, "Starting", hired: Today.AddDays(14)),
                Staff(3, "LongAgo", hired: Today.AddDays(-400)),
                Staff(4, "Left", hired: Today.AddDays(-5), active: false),
                Staff(5, "Unknown")
            }, Departments, Positions, Today);

            Assert.Equal(new[] { "Starting", "Recent" }, result.NewStarters.Select(p => p.Name).ToArray());
        }

        [Fact]
        public void NoStaff_GivesEmptyLists()
        {
            var result = StaffDashboardBuilder.Build(Array.Empty<BsonDocument>(), Departments, Positions, Today);
            Assert.Equal(0, result.Active);
            Assert.Empty(result.Shifts);
            Assert.Empty(result.Departments);
            Assert.Empty(result.NewStarters);
        }
    }
}
