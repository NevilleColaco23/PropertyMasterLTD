using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using MongoDB.Bson;
using Moq;
using PropertyMaster.Application.Bookings;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>Changing bookings needs "write" on the Bookings Report menu; viewing them does not.</summary>
    public class BookingWriteAccessTests
    {
        private const int Admin = 19;
        private const int Staff = 7;
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        private readonly List<BsonDocument> _permissions = new();
        private readonly Mock<IMenuPageAccess> _pages = new();
        private readonly BookingWriteAccess _access;

        public BookingWriteAccessTests()
        {
            // The real page rule, on a menu as it is stored
            var menus = new[] { new BsonDocument { ["_id"] = 10, ["path"] = "/propertyLanding/bookingsReport" } };
            _pages.Setup(p => p.ForUser(Staff, "bookingsReport", It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => MongoMenuPageAccess.Decide(menus, _permissions, Now));
            var admins = new Mock<ISystemAdminStore>();
            admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _access = new BookingWriteAccess(_pages.Object, admins.Object);
        }

        private void Permission(string level, DateTime? to = null) =>
            _permissions.Add(new BsonDocument { ["MenuID"] = 10, ["AccessLevel"] = level, ["isActive"] = true, ["To"] = to ?? Now.AddDays(1) });

        private async Task<IActionResult?> Request(string method, int userId, bool demoGuest = false)
        {
            var claims = new List<Claim> { new("sub", userId.ToString()) };
            if (demoGuest) claims.Add(new Claim("role", "Guest"));
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
            http.Request.Method = method;
            var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>());
            await new BookingWriteAccessFilter(_access).OnAuthorizationAsync(context);
            return context.Result;
        }

        private static void AssertRefused(IActionResult? result)
        {
            var answer = Assert.IsType<ObjectResult>(result);
            Assert.Equal(403, answer.StatusCode);
            Assert.Contains(BookingWriteAccess.RefusalMessage, answer.Value!.ToString());
        }

        [Fact]
        public async Task Write_MayChange()
        {
            Permission("write");
            Assert.Null(await Request("PUT", Staff));
            Assert.Null(await Request("POST", Staff));
        }

        [Fact]
        public async Task ReadOnly_MayView_ButNotChange()
        {
            Permission("read");
            Assert.Null(await Request("GET", Staff));
            AssertRefused(await Request("PUT", Staff));
        }

        [Fact]
        public async Task NoPermission_OrNoAccount_MayNotChange()
        {
            AssertRefused(await Request("POST", Staff));
            AssertRefused(await Request("POST", 0));
        }

        [Fact]
        public async Task ExpiredWrite_MayNotChange()
        {
            Permission("write", to: Now.AddDays(-1));
            AssertRefused(await Request("PUT", Staff));
        }

        [Fact]
        public async Task ASystemAdmin_NeedsNoMenuPermission()
        {
            Assert.Null(await Request("PUT", Admin));
            _pages.Verify(p => p.ForUser(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task TheDemoGuest_IsLeftToItsOwnChecks()
        {
            Assert.Null(await Request("POST", 9, demoGuest: true));
            Assert.NotEmpty(typeof(BookingsController).GetCustomAttributes(typeof(DemoGuestChangesDemoPropertyOnlyAttribute), false));
            Assert.NotEmpty(typeof(RoomBlocksController).GetCustomAttributes(typeof(DemoGuestChangesDemoPropertyOnlyAttribute), false));
        }

        [Fact]
        public void EveryBookingChange_IsCovered()
        {
            Assert.All(new[] { typeof(BookingsController), typeof(RoomBlocksController), typeof(BookingEmailController) },
                c => Assert.Single(c.GetCustomAttributes(typeof(BookingWriteAccessAttribute), false)));
            Assert.Single(typeof(GuestsController).GetMethod(nameof(GuestsController.CreateQuick))!.GetCustomAttributes<BookingWriteAccessAttribute>());
        }

        [Theory]
        [InlineData("write", true)]
        [InlineData("read", false)]
        public async Task TheAppCanAsk(string level, bool canChange)
        {
            Permission(level);
            var controller = TestAccess.SignedIn(new BookingsController(Mock.Of<MediatR.IMediator>()), Staff.ToString());

            var answer = Assert.IsType<OkObjectResult>(await controller.Access(_access));

            Assert.Equal(new { canChange }.ToString(), answer.Value!.ToString());
        }
    }
}
