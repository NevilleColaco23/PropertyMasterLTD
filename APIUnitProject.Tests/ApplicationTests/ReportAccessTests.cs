using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using Moq;
using PropertyMaster.Application.Reports;
using PropertyMaster.WebApi.API.V1;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class ReportAccessTests
    {
        private static BsonDocument Menu(int id, string key) =>
            new() { ["_id"] = id, ["path"] = ReportCalculators.MenuPath(key) };

        private static BsonDocument Perm(int menuId, string level = "read", bool active = true) =>
            new() { ["UserId"] = 7, ["MenuID"] = menuId, ["AccessLevel"] = level, ["isActive"] = active };

        private static readonly BsonDocument[] Menus =
        {
            Menu(101, "revenue"), Menu(102, "occupancy"), Menu(103, "cancellations"),
            new() { ["_id"] = 5, ["path"] = "/propertyLanding/group-master" },
        };

        [Fact]
        public void OnlyReportsWithAnOpenPermission_AreAllowed()
        {
            var allowed = ReportAccessService.AllowedKeys(Menus, new[] { Perm(101), Perm(103, "write") });
            Assert.Equal(new[] { "revenue", "cancellations" }, allowed.OrderBy(k => k == "revenue" ? 0 : 1));
            Assert.DoesNotContain("occupancy", allowed);
        }

        [Fact]
        public void HiddenOrInactivePermission_DoesNotCount()
        {
            var allowed = ReportAccessService.AllowedKeys(Menus, new[] { Perm(101, "hidden"), Perm(102, active: false) });
            Assert.Empty(allowed);
        }

        [Fact]
        public void PermissionOnAnotherMenu_DoesNotOpenAReport()
        {
            Assert.Empty(ReportAccessService.AllowedKeys(Menus, new[] { Perm(5) }));
        }

        [Fact]
        public void ReportWithNoMenuDocument_IsClosedToEveryone()
        {
            // user holds permission 999, but no menu with that id exists for any report
            Assert.Empty(ReportAccessService.AllowedKeys(Array.Empty<BsonDocument>(), new[] { Perm(999) }));
        }

        [Fact]
        public void LegacyCamelCaseFields_AreRead()
        {
            var legacy = new BsonDocument { ["userId"] = 7, ["menuId"] = 102, ["accessLevel"] = "read", ["isActive"] = true };
            Assert.Equal(new[] { "occupancy" }, ReportAccessService.AllowedKeys(Menus, new[] { legacy }));
        }
    }

    public class ReportsControllerTests
    {
        private static ReportsController Controller(Mock<IReportAccessService> access, Mock<IMediator> mediator, string? userId = "7")
        {
            var controller = new ReportsController(mediator.Object, access.Object);
            var identity = userId == null ? new ClaimsIdentity() : new ClaimsIdentity(new[] { new Claim("sub", userId) }, "test");
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
            return controller;
        }

        private static GetReportQuery Query() => new() { From = new DateTime(2026, 5, 1), To = new DateTime(2026, 5, 31) };

        [Fact]
        public async Task GetReport_WithoutAccess_Returns403_AndNeverRunsTheReport()
        {
            var access = new Mock<IReportAccessService>();
            access.Setup(a => a.CanView(7, "revenue", It.IsAny<CancellationToken>())).ReturnsAsync(false);
            var mediator = new Mock<IMediator>();

            var result = await Controller(access, mediator).GetReport("revenue", Query(), default);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result.Result).StatusCode);
            mediator.Verify(m => m.Send(It.IsAny<IRequest<ReportResult>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task GetReport_WithAccess_ReturnsTheReport()
        {
            var access = new Mock<IReportAccessService>();
            access.Setup(a => a.CanView(7, "revenue", It.IsAny<CancellationToken>())).ReturnsAsync(true);
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<GetReportQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ReportResult { Key = "revenue" });

            var result = await Controller(access, mediator).GetReport("revenue", Query(), default);

            Assert.Equal("revenue", Assert.IsType<ReportResult>(Assert.IsType<OkObjectResult>(result.Result).Value).Key);
        }

        [Fact]
        public async Task GetReport_UnknownReport_Returns404()
        {
            var result = await Controller(new Mock<IReportAccessService>(), new Mock<IMediator>()).GetReport("nope", Query(), default);
            Assert.IsType<NotFoundObjectResult>(result.Result);
        }

        [Fact]
        public async Task GetAccess_ReturnsTheSignedInUsersReports()
        {
            var access = new Mock<IReportAccessService>();
            access.Setup(a => a.AllowedReportKeys(7, It.IsAny<CancellationToken>())).ReturnsAsync(new[] { "revenue" });

            var result = await Controller(access, new Mock<IMediator>()).GetAccess(default);

            Assert.Equal(new[] { "revenue" }, Assert.IsAssignableFrom<IReadOnlyList<string>>(Assert.IsType<OkObjectResult>(result.Result).Value));
        }
    }
}
