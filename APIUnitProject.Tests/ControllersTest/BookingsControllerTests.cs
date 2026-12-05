using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.Application.Common.Bookings;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class BookingsControllerTests
    {
        private readonly Mock<IMediator> _mockMediator;
        private readonly BookingsController _controller;

        public BookingsControllerTests()
        {
            _mockMediator = new Mock<IMediator>();
            _controller = new BookingsController(_mockMediator.Object);
        }

        [Fact]
        public async Task GetBookings_ReturnsOkWithMediatorResult()
        {
            // Arrange
            var query = new GetBookingsListQuery();
            var expected = new Mock<IListResponseModel<GetBookingsListDTO>>().Object;
            _mockMediator.Setup(m => m.Send(query, default)).ReturnsAsync(expected);

            // Act
            var result = await WithUser().GetBookings(query, Scope(1));

            // Assert
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Equal(expected, okResult.Value);
        }

        private static IUserPropertyScope Scope(params int[] allowed)
        {
            var scope = new Mock<IUserPropertyScope>();
            scope.Setup(s => s.PropertyIdsAsync(It.IsAny<System.Security.Claims.ClaimsPrincipal>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(allowed);
            return scope.Object;
        }

        private BookingsController WithUser()
        {
            _controller.ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
            return _controller;
        }

        [Fact]
        public async Task GetBookings_OnlyAsksForTheUsersProperties_WhateverTheClientSends()
        {
            var query = new GetBookingsListQuery { PropertyIds = new List<int> { 1, 2, 99 } };
            await WithUser().GetBookings(query, Scope(1, 2, 3));
            Assert.Equal(new[] { 1, 2 }, query.PropertyIds);
        }

        [Fact]
        public async Task GetBookings_WithNoPropertySelected_UsesAllTheUsersProperties()
        {
            var query = new GetBookingsListQuery();
            await WithUser().GetBookings(query, Scope(1, 3));
            Assert.Equal(new[] { 1, 3 }, query.PropertyIds);
        }

        [Fact]
        public async Task GetBookings_WithNoAccessibleProperty_ReturnsNothing_InsteadOfEveryProperty()
        {
            // An empty PropertyIds means "all properties" to the query, so it must never be sent
            var result = await WithUser().GetBookings(new GetBookingsListQuery { PropertyIds = new List<int> { 99 } }, Scope(1));
            var list = Assert.IsAssignableFrom<IListResponseModel<GetBookingsListDTO>>(Assert.IsType<OkObjectResult>(result.Result).Value);
            Assert.Empty(list.Results);
            _mockMediator.Verify(m => m.Send(It.IsAny<GetBookingsListQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task ExportBookings_WithNoAccessibleProperty_IsRefused()
        {
            var result = await WithUser().ExportBookings(new ExportBookingsQuery { PropertyIds = new List<int> { 99 } }, Scope(1));
            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mockMediator.Verify(m => m.Send(It.IsAny<ExportBookingsQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task DemoGuestLogin_IsLimitedToTheDemoProperty()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:DemoPropertyId"] = "-1" }).Build();
            var scope = new MongoUserPropertyScope(new Mock<MongoDB.Driver.IMongoDatabase>().Object, config);
            var guest = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim("role", "Guest") }, "test"));

            Assert.Equal(new[] { -1 }, await scope.PropertyIdsAsync(guest, 5, default));
        }

        [Fact]
        public async Task MoveBookingToRoom_Success_ReturnsOk()
        {
            // Arrange
            var request = new MoveBookingRequest { NewRoomNumber = "101", UserId = 1 };
            PropertyMaster.Domain.Bookings.Bookings? bookingResult = null;
            _mockMediator.Setup(m => m.Send(It.IsAny<MoveBookingCommand>(), default)).ReturnsAsync(bookingResult!);

            // Act
            var result = await _controller.MoveBookingToRoom("booking1", request);

            // Assert
            Assert.IsType<OkObjectResult>(result);
        }

        [Fact]
        public async Task MoveBookingToRoom_InvalidOperation_ReturnsBadRequest()
        {
            // Arrange
            var request = new MoveBookingRequest { NewRoomNumber = "101", UserId = 1 };
            _mockMediator.Setup(m => m.Send(It.IsAny<MoveBookingCommand>(), default))
                .ThrowsAsync(new InvalidOperationException("Room not available"));

            // Act
            var result = await _controller.MoveBookingToRoom("booking1", request);

            // Assert
            Assert.IsType<BadRequestObjectResult>(result);
        }

        [Fact]
        public async Task MoveBookingToRoom_UnexpectedException_ReturnsServerError()
        {
            // Arrange
            var request = new MoveBookingRequest { NewRoomNumber = "101", UserId = 1 };
            _mockMediator.Setup(m => m.Send(It.IsAny<MoveBookingCommand>(), default))
                .ThrowsAsync(new Exception("Unexpected"));

            // Act
            var result = await _controller.MoveBookingToRoom("booking1", request);

            // Assert
            var statusResult = Assert.IsType<ObjectResult>(result);
            Assert.Equal(500, statusResult.StatusCode);
        }

        [Fact]
        public async Task UpdateBookingDates_Success_ReturnsOk()
        {
            // Arrange
            var request = new UpdateBookingDatesRequest
            {
                NewCheckInDate = DateTime.UtcNow,
                NewCheckOutDate = DateTime.UtcNow.AddDays(1),
                UserId = 1
            };
            PropertyMaster.Domain.Bookings.Bookings? bookingResult = null;
            _mockMediator.Setup(m => m.Send(It.IsAny<UpdateBookingDatesCommand>(), default)).ReturnsAsync(bookingResult!);

            // Act
            var result = await _controller.UpdateBookingDates("booking1", request);

            // Assert
            Assert.IsType<OkObjectResult>(result);
        }

        [Fact]
        public async Task CancelBooking_Success_ReturnsOk()
        {
            // Arrange
            var request = new CancelBookingRequest { UserId = 1, CancellationReason = "Change of plans" };
            PropertyMaster.Domain.Bookings.Bookings? bookingResult = null;
            _mockMediator.Setup(m => m.Send(It.IsAny<CancelBookingCommand>(), default)).ReturnsAsync(bookingResult!);

            // Act
            var result = await _controller.CancelBooking("booking1", request);

            // Assert
            Assert.IsType<OkObjectResult>(result);
        }

        [Fact]
        public async Task CancelBooking_InvalidOperation_ReturnsBadRequest()
        {
            // Arrange
            var request = new CancelBookingRequest { UserId = 1 };
            _mockMediator.Setup(m => m.Send(It.IsAny<CancelBookingCommand>(), default))
                .ThrowsAsync(new InvalidOperationException("Already cancelled"));

            // Act
            var result = await _controller.CancelBooking("booking1", request);

            // Assert
            Assert.IsType<BadRequestObjectResult>(result);
        }
    }
}
