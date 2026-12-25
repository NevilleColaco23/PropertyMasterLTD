using System.Security.Claims;
using APIUnitProject.Tests.ControllersTest;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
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
            var allowed = ReportAccessService.AllowedKeys(Menus, new[] { Perm(101), Perm(103, "write") }, null);
            Assert.Equal(new[] { "revenue", "cancellations" }, allowed.OrderBy(k => k == "revenue" ? 0 : 1));
            Assert.DoesNotContain("occupancy", allowed);
        }

        [Fact]
        public void HiddenOrInactivePermission_DoesNotCount()
        {
            var allowed = ReportAccessService.AllowedKeys(Menus, new[] { Perm(101, "hidden"), Perm(102, active: false) }, null);
            Assert.Empty(allowed);
        }

        [Fact]
        public void PermissionOnAnotherMenu_DoesNotOpenAReport()
        {
            Assert.Empty(ReportAccessService.AllowedKeys(Menus, new[] { Perm(5) }, null));
        }

        [Fact]
        public void ReportWithNoMenuDocument_IsClosedToEveryone()
        {
            // user holds permission 999, but no menu with that id exists for any report
            Assert.Empty(ReportAccessService.AllowedKeys(Array.Empty<BsonDocument>(), new[] { Perm(999) }, null));
        }

        [Fact]
        public void LegacyCamelCaseFields_AreRead()
        {
            var legacy = new BsonDocument { ["userId"] = 7, ["menuId"] = 102, ["accessLevel"] = "read", ["isActive"] = true };
            Assert.Equal(new[] { "occupancy" }, ReportAccessService.AllowedKeys(Menus, new[] { legacy }, null));
        }
    }

    public class ReportsControllerTests
    {
        private static ReportsController Controller(Mock<IReportAccessService> access, Mock<IMediator> mediator, string? userId = "7",
            IUserPropertyScope? scope = null)
        {
            var controller = new ReportsController(mediator.Object, access.Object, scope ?? TestAccess.Scope(1, 2).Object);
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

        /// <summary>Runs the revenue report as a user with the given scope; returns the property ids it was run for.</summary>
        private static async Task<List<int>> PropertiesReported(IUserPropertyScope scope, ClaimsPrincipal? user, params int[] requested)
        {
            var access = new Mock<IReportAccessService>();
            access.Setup(a => a.CanView(It.IsAny<int>(), "revenue", It.IsAny<CancellationToken>())).ReturnsAsync(true);
            GetReportQuery? sent = null;
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<GetReportQuery>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<ReportResult>, CancellationToken>((q, _) => sent = (GetReportQuery)q)
                .ReturnsAsync(new ReportResult { Key = "revenue" });

            var controller = Controller(access, mediator, scope: scope);
            if (user != null) controller.ControllerContext.HttpContext.User = user;
            var query = new GetReportQuery { From = new DateTime(2026, 5, 1), To = new DateTime(2026, 5, 31), PropertyIds = requested.ToList() };
            var result = await controller.GetReport("revenue", query, default);

            Assert.IsType<OkObjectResult>(result.Result);
            Assert.NotNull(sent);
            return sent.PropertyIds;
        }

        [Fact]
        public async Task GetReport_NoPropertyIdsSent_CoversOnlyTheUsersOwnProperties()
        {
            Assert.Equal(new[] { 1, 2 }, await PropertiesReported(TestAccess.Scope(1, 2).Object, null));
        }

        [Fact]
        public async Task GetReport_AnotherPropertysId_IsIgnored()
        {
            Assert.Equal(new[] { 2 }, await PropertiesReported(TestAccess.Scope(1, 2).Object, null, 2, 99));
            Assert.Empty(await PropertiesReported(TestAccess.Scope(1, 2).Object, null, 99));
        }

        [Fact]
        public async Task GetReport_DemoGuest_CoversOnlyTheDemoProperty()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:DemoPropertyId"] = "-1" }).Build();
            var scope = new MongoUserPropertyScope(new Mock<IMongoDatabase>().Object, config);
            var guest = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "5"), new Claim("role", "Guest") }, "test"));

            Assert.Equal(new[] { -1 }, await PropertiesReported(scope, guest));
            Assert.Equal(new[] { -1 }, await PropertiesReported(scope, guest, -1, 1));
        }

        [Theory]
        [InlineData("revenue")]
        [InlineData("occupancy")]
        [InlineData("arrivals-departures")]
        [InlineData("outstanding-payments")]
        [InlineData("cancellations")]
        public async Task GetReport_UserWithNoProperties_GetsAnEmptyReport_WithoutUsingTheDatabase(string reportKey)
        {
            // Strict: any use of the database fails the test
            var handler = new GetReportQueryHandler(new Mock<IMongoDatabase>(MockBehavior.Strict).Object);
            var access = new Mock<IReportAccessService>();
            access.Setup(a => a.CanView(7, reportKey, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<GetReportQuery>(), It.IsAny<CancellationToken>()))
                .Returns<IRequest<ReportResult>, CancellationToken>((q, ct) => handler.Handle((GetReportQuery)q, ct));

            var result = await Controller(access, mediator, scope: TestAccess.Scope().Object).GetReport(reportKey, Query(), default);

            var report = Assert.IsType<ReportResult>(Assert.IsType<OkObjectResult>(result.Result).Value);
            Assert.Equal(reportKey, report.Key);
            Assert.NotEmpty(report.Columns);
            Assert.NotEmpty(report.Summary);
            Assert.All(report.Summary.Where(m => m.Format != "text"), m => Assert.Equal(0d, Convert.ToDouble(m.Value)));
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
