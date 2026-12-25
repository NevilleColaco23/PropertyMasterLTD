using MongoDB.Bson;
using Moq;
using PropertyMaster.Application;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.Common.Menus;
using PropertyMaster.Application.Common.Menus.DTO;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.Reports;
using PropertyMaster.Application.UserAccounts;

namespace APIUnitProject.Tests.ApplicationTests.MenuPermissions
{
    /// <summary>A permission counts only while it is active and between its dates, everywhere permissions are read.</summary>
    public class MenuPermissionRuleTests
    {
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        private static BsonDocument Permission(string level = "write", int? fromDays = null, int? toDays = null, bool active = true)
        {
            var p = new BsonDocument { ["UserId"] = 7, ["MenuID"] = 10, ["AccessLevel"] = level, ["isActive"] = active };
            if (fromDays is int f) p["From"] = Now.AddDays(f);
            if (toDays is int t) p["To"] = Now.AddDays(t);
            return p;
        }

        [Theory]
        [InlineData(true, -1, 1, MenuPermissionState.Counts)]
        [InlineData(true, 0, 0, MenuPermissionState.Counts)]       // both ends are included
        [InlineData(true, -9, -1, MenuPermissionState.Expired)]
        [InlineData(true, 1, 9, MenuPermissionState.NotStarted)]
        [InlineData(true, null, null, MenuPermissionState.Counts)]
        [InlineData(true, null, -1, MenuPermissionState.Expired)]
        [InlineData(true, 1, null, MenuPermissionState.NotStarted)]
        [InlineData(false, -1, 1, MenuPermissionState.SwitchedOff)]
        public void Rule(bool active, int? fromDays, int? toDays, MenuPermissionState expected)
        {
            var state = MenuPermissionRule.StateOf(active, fromDays is int f ? Now.AddDays(f) : null, toDays is int t ? Now.AddDays(t) : null, Now);

            Assert.Equal(expected, state);
            Assert.Equal(expected == MenuPermissionState.Counts, MenuPermissionRule.Counts(Permission("write", fromDays, toDays, active), Now));
        }

        [Fact]
        public void EmptyDates_StoredAsNullOrYearOne_MeanNoLimit()
        {
            Assert.Equal(MenuPermissionState.Counts, MenuPermissionRule.StateOf(true, DateTime.MinValue, DateTime.MinValue, Now));
            var stored = Permission();
            stored["From"] = BsonNull.Value;
            stored["To"] = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
            Assert.True(MenuPermissionRule.Counts(stored, Now));
        }

        [Fact]
        public void TwoPermissionsForAMenu_OnlyTheOneThatHasNotExpiredCounts()
        {
            var menus = new[] { new BsonDocument { ["_id"] = 10, ["path"] = "/propertyLanding/property-master" } };
            var permissions = new[] { Permission("write", toDays: -1), Permission("read", toDays: 1) };

            Assert.Equal(new PageAccess(true, false), MongoMenuPageAccess.Decide(menus, permissions, Now));
            var user = BsonDocument.Parse("{ _id: 7, PropertyAccessList: [ { Id: 1, IsActive: true } ] }");
            var guests = GuestMasterAccess.Decide(menus, permissions, user, Now);   // also Staff Master and Rooms Master
            Assert.Equal((true, false), (guests.CanView, guests.CanEdit));
            Assert.False(GuestMasterAccess.Decide(menus, permissions.Take(1), user, Now).CanView);
        }

        [Fact]
        public void Reports_OpenOnlyWhileThePermissionCounts()
        {
            var menus = new[] { new BsonDocument { ["_id"] = 10, ["path"] = ReportCalculators.MenuPath("revenue") } };

            Assert.Empty(ReportAccessService.AllowedKeys(menus, new[] { Permission(toDays: -1) }, Now));
            Assert.Empty(ReportAccessService.AllowedKeys(menus, new[] { Permission(fromDays: 1) }, Now));
            Assert.Equal(new[] { "revenue" }, ReportAccessService.AllowedKeys(menus, new[] { Permission(toDays: -1), Permission("read") }, Now));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TheMenu_IsFilteredByTheSameRule_ExceptTheDatesForASystemAdmin(bool admin)
        {
            var queries = new List<BsonDocument>();
            var repository = new Mock<IMenuPermissionRepository>();
            repository.Setup(r => r.GetListBy<GetMenuPermissionMappingListDTO>(MongoCollections.MenuPermissionsCollection, It.IsAny<INamedQuery>()))
                .Callback<string, INamedQuery>((_, q) => queries.Add(q.BsonPipeline![0].AsBsonDocument["$match"].AsBsonDocument))
                .Returns(new List<GetMenuPermissionMappingListDTO>());
            var work = new Mock<IUnitOfWork>();
            work.SetupGet(w => w.MenuPermissions).Returns(repository.Object);
            var admins = new Mock<ISystemAdminStore>();
            admins.Setup(a => a.IsSystemAdminAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(admin);

            await new GetMenuListQueryHandler(work.Object, admins.Object, new FixedClock()).Handle(new GetMenuListQuery { userId = 7 }, default);
            await new GetInitialDataForLandingPageQueryHandler(work.Object, admins.Object, new FixedClock())
                .Handle(new GetInitialDataForLandingPageQuery { userId = 7 }, default);

            Assert.Equal(2, queries.Count);
            Assert.All(queries, q =>
            {
                Assert.Equal(7, q["UserId"].AsInt32);
                Assert.True(q["isActive"].AsBoolean);
                Assert.Equal("hidden", q["AccessLevel"]["$ne"].AsString);
                Assert.Equal(!admin, q.Contains("$nor"));
                if (admin) return;
                Assert.Equal(Now, q["$nor"][0]["From"]["$gt"].ToUniversalTime());
                Assert.Equal(Now, q["$nor"][1]["To"]["$lt"].ToUniversalTime());
            });
        }

        [Fact]
        public async Task ASystemAdminsAccess_DoesNotEndWithTheDates()
        {
            var admins = new Mock<ISystemAdminStore>();
            admins.Setup(a => a.IsSystemAdminAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(true);

            Assert.Null(await MenuPermissionRule.AsOfAsync(admins.Object, new FixedClock(), 1, default));
            Assert.Equal(Now, await MenuPermissionRule.AsOfAsync(admins.Object, new FixedClock(), 2, default));
            Assert.True(MenuPermissionRule.Counts(Permission(toDays: -1), null));
            Assert.False(MenuPermissionRule.Counts(Permission(active: false), null));
        }

        private sealed class FixedClock : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => new(Now);
        }
    }
}
