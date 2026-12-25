using System.Security.Claims;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using Moq;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>Who may use an admin page's API: Menu Access Mapping permissions, system admins, never the guest demo.</summary>
    public class MenuPageAccessTests
    {
        private static BsonDocument Menu(long id) => new() { ["_id"] = id, ["path"] = "/propertyLanding/property-master" };

        private static BsonDocument Permission(long menuId, string level, bool active = true) =>
            new() { ["UserId"] = 5, ["MenuID"] = menuId, ["AccessLevel"] = level, ["isActive"] = active };

        [Theory]
        [InlineData("/propertyLanding/property-master", true)]
        [InlineData("propertyLanding/property-master", true)]
        [InlineData("property-master", true)]
        [InlineData("/propertyLanding/property-master/", true)]
        [InlineData("/propertyLanding/PROPERTY-MASTER", true)]
        [InlineData("/propertyLanding/property-master-archive", false)]
        [InlineData("/propertyLanding/old-property-master", false)]
        public void RoutePattern_MatchesMenusThatOpenThePage(string path, bool matches)
        {
            var pattern = new Regex(MongoMenuPageAccess.RoutePattern("property-master"), RegexOptions.IgnoreCase);
            Assert.Equal(matches, pattern.IsMatch(path));
        }

        [Fact]
        public void Decide_WritePermission_GivesViewAndEdit()
        {
            var access = MongoMenuPageAccess.Decide(new[] { Menu(10) }, new[] { Permission(10, "Write") }, null);
            Assert.Equal(new PageAccess(true, true), access);
        }

        [Fact]
        public void Decide_ReadPermission_GivesViewOnly()
        {
            var access = MongoMenuPageAccess.Decide(new[] { Menu(10) }, new[] { Permission(10, "read") }, null);
            Assert.Equal(new PageAccess(true, false), access);
        }

        [Fact]
        public void Decide_InactivePermission_OrOtherMenu_GivesNothing()
        {
            Assert.Equal(PageAccess.None, MongoMenuPageAccess.Decide(new[] { Menu(10) }, new[] { Permission(10, "write", active: false) }, null));
            Assert.Equal(PageAccess.None, MongoMenuPageAccess.Decide(new[] { Menu(10) }, new[] { Permission(11, "write") }, null));
            Assert.Equal(PageAccess.None, MongoMenuPageAccess.Decide(Array.Empty<BsonDocument>(), new[] { Permission(10, "write") }, null));
        }

        private static ClaimsPrincipal User(bool guest = false) => new(new ClaimsIdentity(
            guest ? new[] { new Claim("sub", "5"), new Claim("role", "Guest") } : new[] { new Claim("sub", "5") }, "test"));

        private static PageAccessGuard Guard(PageAccess menuAccess, bool isAdmin)
        {
            var menus = new Mock<IMenuPageAccess>();
            menus.Setup(m => m.ForUser(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(menuAccess);
            var admins = new Mock<ISystemAdminStore>();
            admins.Setup(a => a.IsSystemAdminAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(isAdmin);
            return new PageAccessGuard(menus.Object, admins.Object);
        }

        [Fact]
        public async Task Guard_SystemAdmin_HasFullAccess_WithoutAMenuPermission()
            => Assert.Equal(PageAccess.Full, await Guard(PageAccess.None, isAdmin: true).ForAsync(User(), 5, AppPages.PropertyMaster, default));

        [Fact]
        public async Task Guard_OtherUser_GetsTheMenuPermission()
            => Assert.Equal(new PageAccess(true, false), await Guard(new PageAccess(true, false), isAdmin: false).ForAsync(User(), 5, AppPages.PropertyMaster, default));

        [Fact]
        public async Task Guard_GuestDemoLogin_GetsNothing_EvenWithAPermission()
            => Assert.Equal(PageAccess.None, await Guard(PageAccess.Full, isAdmin: true).ForAsync(User(guest: true), 5, AppPages.MenuAccessMapping, default));

        [Fact]
        public async Task Guard_NoNumericUser_GetsNothing()
            => Assert.Equal(PageAccess.None, await Guard(PageAccess.Full, isAdmin: true).ForAsync(User(), 0, AppPages.MenuAccessMapping, default));
    }
}
