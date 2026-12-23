using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.AccessReport;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.WebApi.API.V1;
using System.Security.Claims;
using Xunit;

namespace APIUnitProject.Tests.ControllersTest
{
    public class AccessReportTests
    {
        private const int Admin = 19;
        private const int Other = 42;

        private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<ISystemAdminStore> _admins = new();
        private readonly Mock<IAccessReportStore> _store = new();

        private AccessReportController ControllerFor(int userId)
        {
            var controller = new AccessReportController(_mediator.Object, _admins.Object);
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "test");
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
            return controller;
        }

        private AccessReportHandlers Handlers() => new(_store.Object, new FixedClock(Now));

        private static BsonDocument Render(FilterDefinition<UserActivityLog> filter) =>
            filter.Render(BsonSerializer.SerializerRegistry.GetSerializer<UserActivityLog>(), BsonSerializer.SerializerRegistry);

        // ----- Controller: system admins only -----

        [Fact]
        public async Task Get_NotSystemAdmin_Is403_AndReadsNothing()
        {
            var result = await ControllerFor(Other).Get(null, null, null, null, null, null, null, null);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<AccessReportQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Options_NotSystemAdmin_Is403()
        {
            var result = await ControllerFor(Other).Options(default);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<AccessReportOptionsQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Get_SystemAdmin_SendsTheFilters()
        {
            _admins.Setup(a => a.IsSystemAdminAsync(Admin, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _mediator.Setup(m => m.Send(It.IsAny<AccessReportQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AccessReportPageDto(new(), 0, 1, 50, Now, Now, new AccessReportTotalsDto(0, 0, 0, 0)));

            var result = await ControllerFor(Admin).Get(null, null, 7, 3, "Bookings", "Update", "failed", "smith", 2, 25);

            Assert.IsType<OkObjectResult>(result);
            _mediator.Verify(m => m.Send(
                It.Is<AccessReportQuery>(q => q.UserId == 7 && q.PropertyId == 3 && q.Module == "Bookings" && q.ActivityType == "Update"
                                              && q.Outcome == "failed" && q.Search == "smith" && q.Page == 2 && q.PageSize == 25),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData("/propertyLanding/access-report")]
        [InlineData("propertyLanding/access-report")]
        public void AccessReportMenu_IsAdminOnly(string path) => Assert.True(SystemAdminMenus.IsAdminOnly(path));

        // ----- Period -----

        [Fact]
        public void Range_Default_IsTheLastSevenDays()
        {
            var (from, to) = AccessReportFilter.Range(null, null, Now);

            Assert.Equal(Now, to);
            Assert.Equal(Now.AddDays(-7), from);
        }

        [Fact]
        public void Range_Reversed_IsSwapped()
        {
            var early = Now.AddDays(-3);
            var (from, to) = AccessReportFilter.Range(Now, early, Now);

            Assert.Equal(early, from);
            Assert.Equal(Now, to);
        }

        // ----- Filter -----

        [Fact]
        public void Build_AppliesEveryFilter()
        {
            var q = new AccessReportQuery(UserId: 7, PropertyId: 3, Module: " Bookings ", ActivityType: "update", Outcome: "FAILED");
            var json = Render(AccessReportFilter.Build(q, Now.AddDays(-1), Now)).ToString();

            Assert.Contains("\"UserId\" : 7", json);
            Assert.Contains("\"PropertyId\" : 3", json);
            Assert.Contains("\"Module\" : \"Bookings\"", json);
            Assert.Contains("\"ActivityType\" : \"Update\"", json);
            Assert.Contains("\"IsSuccess\" : false", json);
            Assert.Contains("\"Timestamp\"", json);
        }

        [Fact]
        public void Build_UnknownActivityTypeAndOutcome_AreIgnored()
        {
            var q = new AccessReportQuery(ActivityType: "Teleport", Outcome: "maybe");
            var json = Render(AccessReportFilter.Build(q, Now.AddDays(-1), Now)).ToString();

            Assert.DoesNotContain("ActivityType", json);
            Assert.DoesNotContain("IsSuccess", json);
        }

        [Fact]
        public void Build_Search_IsMatchedAsTyped_NotAsAPattern()
        {
            var q = new AccessReportQuery(Search: "a.b(c");
            var json = Render(AccessReportFilter.Build(q, Now.AddDays(-1), Now)).ToString();

            Assert.Contains(@"/a\.b\(c/i", json);
            Assert.Contains("\"IPAddress\"", json);
        }

        [Theory]
        [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36", "Chrome on Windows")]
        [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 Edg/131.0", "Edge on Windows")]
        [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "Safari on iOS")]
        [InlineData("Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36", "Chrome on Android")]
        [InlineData("PostmanRuntime/7.43.0", "PostmanRuntime/7.43.0")]
        [InlineData(null, null)]
        public void DeviceLabel_NamesBrowserAndSystem(string? ua, string? expected) =>
            Assert.Equal(expected, AccessReportFilter.DeviceLabel(ua));

        // ----- Handler -----

        [Fact]
        public async Task Handle_ClampsPaging_AndMapsRows()
        {
            _store.Setup(s => s.CountAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);
            _store.Setup(s => s.DistinctUserCountAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);
            _store.Setup(s => s.PropertyNamesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<int, string> { [3] = "Sunset Villa" });
            _store.Setup(s => s.PageAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), 0, AccessReportFilter.MaxPageSize, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<UserActivityLog>
                {
                    new()
                    {
                        Id = 5, UserId = 7, Username = "", PropertyId = 3, ActivityType = ActivityType.Update, Action = "Updated booking",
                        IsSuccess = false, ErrorMessage = new string('x', 400), StackTrace = "secret stack",
                        Metadata = new Dictionary<string, object> { ["Changes"] = "Price: 1 → 2", ["EntityRef"] = "B-9" },
                        UserAgent = "Mozilla/5.0 (Windows NT 10.0) Chrome/131.0", IPAddress = "10.0.0.1"
                    }
                });

            var page = await Handlers().Handle(new AccessReportQuery(Page: -4, PageSize: 10_000), default);

            Assert.Equal(1, page.Page);
            Assert.Equal(AccessReportFilter.MaxPageSize, page.PageSize);
            var row = Assert.Single(page.Rows);
            Assert.Equal("User 7", row.Username);
            Assert.Equal("Sunset Villa", row.PropertyName);
            Assert.Equal("Update", row.ActivityType);
            Assert.Equal("Price: 1 → 2", row.Changes);
            Assert.Equal("B-9", row.EntityRef);
            Assert.Equal("Chrome on Windows", row.Device);
            Assert.True(row.ErrorMessage!.Length <= 301);
        }

        [Fact]
        public async Task Handle_NothingMatches_SkipsTheOtherQueries()
        {
            _store.Setup(s => s.CountAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);

            var page = await Handlers().Handle(new AccessReportQuery(), default);

            Assert.Empty(page.Rows);
            Assert.Equal(0, page.Totals.Actions);
            _store.Verify(s => s.PageAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        private sealed class FixedClock(DateTime now) : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => new(now);
        }
    }
}
