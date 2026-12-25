using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.UserAccessReport;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.WebApi.API.V1;
using System.Security.Claims;
using Xunit;

namespace APIUnitProject.Tests.ControllersTest
{
    public class UserAccessReportTests
    {
        private const int Admin = 19;
        private const int Other = 42;
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<ISystemAdminStore> _admins = new();

        private UserAccessReportController ControllerFor(int userId)
        {
            var controller = new UserAccessReportController(_mediator.Object, _admins.Object);
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "test");
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
            return controller;
        }

        private static UserAccountDto User(int id, bool admin = false, bool active = true, string? staffName = null) =>
            new(id, $"user{id}", $"user{id}@example.com", null, true, active, false, null, null, admin, staffName, null, new());

        private static MenuRecord Menu(int id, string label, string? path, int? parent = null, int order = 0, bool visible = true,
            params string[] subItems) =>
            new(id, label, path, parent, order, visible, subItems.Select((s, i) => (s, i)).ToList());

        private static UserAccessCellDto? Cell(UserAccessReportDto r, int userId, int menuId) =>
            r.Access.SingleOrDefault(c => c.UserId == userId && c.MenuId == menuId);

        // ----- Controller -----

        [Fact]
        public async Task Get_NotSystemAdmin_Is403_AndReadsNothing()
        {
            var result = await ControllerFor(Other).Get(default);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<GetUserAccessReportQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Get_SystemAdmin_IsOk()
        {
            _admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _mediator.Setup(m => m.Send(It.IsAny<GetUserAccessReportQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new UserAccessReportDto(new(), new(), new()));

            Assert.IsType<OkObjectResult>(await ControllerFor(Admin).Get(default));
        }

        [Theory]
        [InlineData("/propertyLanding/user-access-report")]
        [InlineData("propertyLanding/user-access-report")]
        public void UserAccessReportMenu_IsAdminOnly(string path) => Assert.True(SystemAdminMenus.IsAdminOnly(path));

        // ----- Rules -----

        [Fact]
        public void ActiveWriteAndRead_AreShownAsGiven_AndCounted()
        {
            var r = UserAccessRules.Build(
                new[] { User(1) },
                new[] { Menu(10, "Bookings", "/propertyLanding/bookingsReport"), Menu(11, "Guest Master", "/propertyLanding/guest-master") },
                new[] { new PermissionRecord(1, 10, "write", true), new PermissionRecord(1, 11, "READ", true) }, Now);

            Assert.Equal(AccessLevels.Write, Cell(r, 1, 10)!.Level);
            Assert.Equal(AccessLevels.Read, Cell(r, 1, 11)!.Level);
            Assert.Equal(1, r.Users[0].WriteCount);
            Assert.Equal(1, r.Users[0].ReadCount);
        }

        [Fact]
        public void SwitchedOffPermission_IsNone_WithANote()
        {
            var r = UserAccessRules.Build(new[] { User(1) }, new[] { Menu(10, "Bookings", "/b") },
                new[] { new PermissionRecord(1, 10, "write", false) }, Now);

            var cell = Cell(r, 1, 10)!;
            Assert.Equal(AccessLevels.None, cell.Level);
            Assert.Equal(AccessLevels.Write, cell.Granted);
            Assert.Equal("Permission is switched off", cell.Note);
        }

        [Fact]
        public void ExpiredOrNotStartedPermission_IsNone_WithItsReason()
        {
            var r = UserAccessRules.Build(new[] { User(1), User(2, admin: true) }, new[] { Menu(10, "Bookings", "/b"), Menu(11, "Guests", "/g") }, new[]
            {
                new PermissionRecord(1, 10, "write", true, Now.AddDays(-9), Now.AddDays(-1)),
                new PermissionRecord(1, 11, "read", true, Now.AddDays(1), Now.AddDays(9)),
                new PermissionRecord(2, 10, "write", true, Now.AddDays(-9), Now.AddDays(-1))
            }, Now);

            Assert.Equal((AccessLevels.None, "Expired"), (Cell(r, 1, 10)!.Level, Cell(r, 1, 10)!.Note));
            Assert.Equal((AccessLevels.None, "Not started yet"), (Cell(r, 1, 11)!.Level, Cell(r, 1, 11)!.Note));
            Assert.Equal(AccessLevels.Write, Cell(r, 2, 10)!.Level);   // a system admin's access doesn't end with the dates
        }

        [Fact]
        public void TwoPermissions_OneExpired_TheOtherCounts()
        {
            var r = UserAccessRules.Build(new[] { User(1) }, new[] { Menu(10, "Bookings", "/b") }, new[]
            {
                new PermissionRecord(1, 10, "write", true, null, Now.AddDays(-1)), new PermissionRecord(1, 10, "read", true)
            }, Now);

            var cell = Assert.Single(r.Access);
            Assert.Equal((AccessLevels.Read, null), (cell.Level, cell.Note));
        }

        [Fact]
        public void HiddenPermission_IsHidden()
        {
            var r = UserAccessRules.Build(new[] { User(1) }, new[] { Menu(10, "Bookings", "/b") },
                new[] { new PermissionRecord(1, 10, "hidden", true) }, Now);

            Assert.Equal(AccessLevels.Hidden, Cell(r, 1, 10)!.Level);
        }

        [Fact]
        public void AdminOnlyScreen_IsNoneForOthers_AndOpenForAdmins()
        {
            var menus = new[] { Menu(10, "User Account Master", SystemAdminMenus.UserAccountMasterPath) };
            var r = UserAccessRules.Build(new[] { User(1), User(2, admin: true) }, menus,
                new[] { new PermissionRecord(1, 10, "write", true), new PermissionRecord(2, 10, "write", true) }, Now);

            Assert.True(r.Screens.Single().AdminOnly);
            Assert.Equal(AccessLevels.None, Cell(r, 1, 10)!.Level);
            Assert.Equal("System admins only", Cell(r, 1, 10)!.Note);
            Assert.Equal(AccessLevels.Write, Cell(r, 2, 10)!.Level);
        }

        [Fact]
        public void MenuSwitchedOffForEveryone_IsNone()
        {
            var r = UserAccessRules.Build(new[] { User(1) }, new[] { Menu(10, "Old", "/old", visible: false) },
                new[] { new PermissionRecord(1, 10, "write", true) }, Now);

            Assert.Equal(AccessLevels.None, Cell(r, 1, 10)!.Level);
        }

        [Fact]
        public void SeveralPermissions_TheStrongestActiveOneCounts()
        {
            var r = UserAccessRules.Build(new[] { User(1) }, new[] { Menu(10, "Bookings", "/b") },
                new[] { new PermissionRecord(1, 10, "read", true), new PermissionRecord(1, 10, "write", true), new PermissionRecord(1, 10, "write", false) }, Now);

            Assert.Equal(AccessLevels.Write, Assert.Single(r.Access).Level);
        }

        [Fact]
        public void DeactivatedLogin_KeepsItsLevel_WithANote()
        {
            var r = UserAccessRules.Build(new[] { User(1, active: false) }, new[] { Menu(10, "Bookings", "/b") },
                new[] { new PermissionRecord(1, 10, "write", true) }, Now);

            Assert.Equal(AccessLevels.Write, Cell(r, 1, 10)!.Level);
            Assert.Equal("Login is deactivated", Cell(r, 1, 10)!.Note);
        }

        [Fact]
        public void GroupOnlyMenu_IsNotAScreen_AndChildrenAreInItsSection()
        {
            var menus = new[]
            {
                Menu(1, "Admin Reports", null, order: 5),
                Menu(2, "Access Report", SystemAdminMenus.AccessReportPath, parent: 1, order: 6),
                Menu(3, "Staff", null, order: 2, subItems: new[] { "Staff Master", "Departments" })
            };

            var r = UserAccessRules.Build(new[] { User(1) }, menus, Array.Empty<PermissionRecord>(), Now);

            Assert.DoesNotContain(r.Screens, s => s.MenuId == 1);
            Assert.Equal("Admin Reports", r.Screens.Single(s => s.MenuId == 2).Section);
            Assert.Equal(new[] { "Staff Master", "Departments" }, r.Screens.Single(s => s.MenuId == 3).SubScreens);
            Assert.Equal(new[] { 3, 2 }, r.Screens.Select(s => s.MenuId));
        }

        [Fact]
        public void PermissionsForUnknownUsersOrMenus_AreLeftOut()
        {
            var r = UserAccessRules.Build(new[] { User(1) }, new[] { Menu(10, "Bookings", "/b") },
                new[] { new PermissionRecord(99, 10, "write", true), new PermissionRecord(1, 77, "write", true) }, Now);

            Assert.Empty(r.Access);
        }
    }
}
