using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Dashboard.DTOs;
using PropertyMaster.Application.Dashboard.Queries;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class DashboardControllerTests
    {
        private const int Me = 1;

        private readonly Mock<IMediator> _mockMediator;
        private readonly Mock<IUserPropertyScope> _scope;
        private readonly DashboardController _controller;

        public DashboardControllerTests()
        {
            _mockMediator = new Mock<IMediator>();
            _scope = new Mock<IUserPropertyScope>();
            AllowProperties(1, 2);
            _controller = SignedInAs(Me.ToString());
        }

        private void AllowProperties(params int[] allowed) =>
            _scope.Setup(s => s.PropertyIdsAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                  .ReturnsAsync(allowed);

        /// <summary>A controller whose request is signed in with the given "sub" claim (the way the JWT arrives).</summary>
        private DashboardController SignedInAs(string sub)
        {
            var controller = new DashboardController(_mockMediator.Object, _scope.Object);
            var identity = new ClaimsIdentity(new[] { new Claim("sub", sub) }, "test");
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
            return controller;
        }

        [Theory]
        [InlineData(-5, 1)]
        [InlineData(0, 1)]
        [InlineData(100, 100)]
        [InlineData(1_000_000, 100)]
        public async Task ListSizes_AreLimited(int requested, int used)
        {
            await _controller.GetRecentActivity(Me, requested);
            await _controller.GetRecentBookings(Me, requested);
            await _controller.GetWidgetData("w", requested);

            _mockMediator.Verify(m => m.Send(It.Is<GetRecentActivityQuery>(q => q.Limit == used), It.IsAny<CancellationToken>()), Times.Once);
            _mockMediator.Verify(m => m.Send(It.Is<GetRecentBookingsQuery>(q => q.Limit == used), It.IsAny<CancellationToken>()), Times.Once);
            _mockMediator.Verify(m => m.Send(It.Is<GetWidgetDataQuery>(q => q.Limit == used), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(-1, 1)]
        [InlineData(90, 90)]
        [InlineData(int.MaxValue, 366)]
        public async Task DaysBack_IsLimited(int requested, int used)
        {
            await _controller.GetBookingTrends(Me, requested);

            _mockMediator.Verify(m => m.Send(It.Is<GetBookingTrendsQuery>(q => q.DaysBack == used), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task GetUserDashboard_Found_ReturnsOk()
        {
            // Arrange
            var expected = new DashboardConfigurationDTO { UserId = Me, Id = "dash1" };
            _mockMediator.Setup(m => m.Send(It.Is<GetDashboardByUserIdQuery>(q => q.UserId == Me), default))
                .ReturnsAsync(expected);

            // Act
            var result = await _controller.GetUserDashboard(Me);

            // Assert
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Equal(expected, okResult.Value);
        }

        [Fact]
        public async Task GetUserDashboard_NotFound_ReturnsNotFound()
        {
            // Arrange
            _mockMediator.Setup(m => m.Send(It.IsAny<GetDashboardByUserIdQuery>(), default))
                .ReturnsAsync((DashboardConfigurationDTO?)null);

            // Act
            var result = await _controller.GetUserDashboard(Me);

            // Assert
            Assert.IsType<NotFoundObjectResult>(result.Result);
        }

        [Fact]
        public async Task GetAllUserDashboards_ReturnsOkWithList()
        {
            // Arrange
            var expected = new List<DashboardConfigurationDTO> { new() { UserId = Me, Id = "dash1" } };
            _mockMediator.Setup(m => m.Send(It.Is<GetUserDashboardsQuery>(q => q.UserId == Me), default))
                .ReturnsAsync(expected);

            // Act
            var result = await _controller.GetAllUserDashboards(Me);

            // Assert
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Equal(expected, okResult.Value);
        }

        [Fact]
        public async Task GetUserDashboard_UsesTheSignedInUser_NotTheUserIdInTheUrl()
        {
            await _controller.GetUserDashboard(userId: 99);

            _mockMediator.Verify(m => m.Send(It.Is<GetDashboardByUserIdQuery>(q => q.UserId == Me), It.IsAny<CancellationToken>()), Times.Once);
            _mockMediator.Verify(m => m.Send(It.Is<GetDashboardByUserIdQuery>(q => q.UserId == 99), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task DeleteDashboard_OnlyDeletesForTheSignedInUser()
        {
            _mockMediator.Setup(m => m.Send(It.IsAny<DeleteDashboardConfigurationCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            await _controller.DeleteDashboard("dash1", userId: 99);

            _mockMediator.Verify(m => m.Send(It.Is<DeleteDashboardConfigurationCommand>(c => c.Id == "dash1" && c.UserId == Me), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task SetDefaultDashboard_OnlyForTheSignedInUser()
        {
            _mockMediator.Setup(m => m.Send(It.IsAny<SetDefaultDashboardCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

            await _controller.SetDefaultDashboard("dash1", userId: 99);

            _mockMediator.Verify(m => m.Send(It.Is<SetDefaultDashboardCommand>(c => c.DashboardId == "dash1" && c.UserId == Me), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task SaveDashboard_SavesForTheSignedInUser_WhateverUserIdTheBodyHolds()
        {
            var command = new SaveDashboardConfigurationCommand { Id = "dash1", UserId = 99 };
            _mockMediator.Setup(m => m.Send(command, It.IsAny<CancellationToken>())).ReturnsAsync("dash1");

            await _controller.SaveDashboard(command);

            Assert.Equal(Me, command.UserId);
        }

        [Fact]
        public async Task ResetToTemplate_ResetsTheSignedInUsersDashboard()
        {
            var command = new ResetDashboardToTemplateCommand { UserId = 99 };
            _mockMediator.Setup(m => m.Send(command, It.IsAny<CancellationToken>())).ReturnsAsync("dash1");

            await _controller.ResetToTemplate(command);

            Assert.Equal(Me, command.UserId);
        }

        [Theory]
        [InlineData("ext:Google:someone@example.com")]
        [InlineData("0")]
        public async Task WithoutANumericSignedInUser_NothingIsReadOrChanged(string sub)
        {
            var controller = SignedInAs(sub);

            var save = await controller.SaveDashboard(new SaveDashboardConfigurationCommand { UserId = 5 });
            var reset = await controller.ResetToTemplate(new ResetDashboardToTemplateCommand { UserId = 5 });
            var delete = await controller.DeleteDashboard("dash1", userId: 5);
            var all = await controller.GetAllUserDashboards(5);

            Assert.Equal(403, Assert.IsType<ObjectResult>(save.Result).StatusCode);
            Assert.Equal(403, Assert.IsType<ObjectResult>(reset.Result).StatusCode);
            Assert.IsType<NotFoundObjectResult>(delete);
            Assert.Empty(Assert.IsType<List<DashboardConfigurationDTO>>(Assert.IsType<OkObjectResult>(all.Result).Value));
            _mockMediator.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task BookingsWithGuests_OnlyAsksForTheUsersProperties_WhateverTheClientSends()
        {
            _mockMediator.Setup(m => m.Send(It.IsAny<GetBookingsWithGuestsQuery>(), It.IsAny<CancellationToken>()))
                         .ReturnsAsync(new List<BookingWithGuestDTO>());

            await _controller.GetBookingsWithGuests(userId: 99, propertyIds: new List<int> { 1, 2, 99 });

            _mockMediator.Verify(m => m.Send(
                It.Is<GetBookingsWithGuestsQuery>(q => q.UserId == Me && q.PropertyIds.SequenceEqual(new[] { 1, 2 })),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task BookingsWithGuests_WithNoPropertySelected_UsesAllTheUsersProperties()
        {
            _mockMediator.Setup(m => m.Send(It.IsAny<GetBookingsWithGuestsQuery>(), It.IsAny<CancellationToken>()))
                         .ReturnsAsync(new List<BookingWithGuestDTO>());

            await _controller.GetBookingsWithGuests(userId: Me);

            _mockMediator.Verify(m => m.Send(
                It.Is<GetBookingsWithGuestsQuery>(q => q.PropertyIds.SequenceEqual(new[] { 1, 2 })),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task DataEndpoints_WithNoAccessibleProperty_ReturnNothing_InsteadOfEveryProperty()
        {
            // An empty PropertyIds means "every property" to the handlers, so it must never reach them
            AllowProperties();

            var withGuests = await _controller.GetBookingsWithGuests(userId: Me, propertyIds: new List<int> { 1 });
            var rooms = await _controller.GetRoomsByProperty(userId: Me);
            var recent = await _controller.GetRecentBookings(userId: Me);
            var calendar = await _controller.GetCalendarEvents(userId: Me);
            var trends = await _controller.GetBookingTrends(userId: Me);
            var widget = await _controller.GetWidgetData("arrivals-today");
            var properties = await _controller.GetTotalPropertiesKpi(userId: Me);
            var bookingsToday = await _controller.GetBookingsTodayKpi(userId: Me);

            Assert.Empty(Assert.IsType<List<BookingWithGuestDTO>>(Assert.IsType<OkObjectResult>(withGuests.Result).Value));
            Assert.Empty(Assert.IsType<List<GetRoomListDTO>>(Assert.IsType<OkObjectResult>(rooms.Result).Value));
            Assert.Empty(Assert.IsType<List<RecentBookingResponse>>(Assert.IsType<OkObjectResult>(recent.Result).Value));
            Assert.Empty(Assert.IsType<List<CalendarEventResponse>>(Assert.IsType<OkObjectResult>(calendar.Result).Value));
            Assert.Empty(Assert.IsType<BookingTrendsResponse>(Assert.IsType<OkObjectResult>(trends.Result).Value).Labels);
            Assert.Empty(Assert.IsType<WidgetDataResponse>(Assert.IsType<OkObjectResult>(widget.Result).Value).Items);
            Assert.Equal(0, Assert.IsType<KpiValueResponse>(Assert.IsType<OkObjectResult>(properties.Result).Value).Value);
            Assert.Equal(0, Assert.IsType<KpiValueResponse>(Assert.IsType<OkObjectResult>(bookingsToday.Result).Value).Value);
            _mockMediator.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task TotalPropertiesKpi_CountsOnlyTheUsersProperties()
        {
            _mockMediator.Setup(m => m.Send(It.IsAny<GetTotalPropertiesQuery>(), It.IsAny<CancellationToken>()))
                         .ReturnsAsync(new KpiValueResponse { WidgetId = "total-properties", Value = 2 });

            await _controller.GetTotalPropertiesKpi(userId: 99);

            _mockMediator.Verify(m => m.Send(
                It.Is<GetTotalPropertiesQuery>(q => q.UserId == Me && q.PropertyIds.SequenceEqual(new[] { 1, 2 })),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task RecentActivity_IsTheSignedInUsersOwn()
        {
            _mockMediator.Setup(m => m.Send(It.IsAny<GetRecentActivityQuery>(), It.IsAny<CancellationToken>()))
                         .ReturnsAsync(new List<ActivityItemResponse>());

            await _controller.GetRecentActivity(userId: 99);

            _mockMediator.Verify(m => m.Send(
                It.Is<GetRecentActivityQuery>(q => q.UserId == Me && q.PropertyIds.SequenceEqual(new[] { 1, 2 })),
                It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
