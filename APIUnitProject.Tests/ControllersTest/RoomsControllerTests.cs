using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;
using MongoDB.Driver;
using PropertyMaster.Application.Assistant;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class RoomsControllerTests
    {
        private readonly Mock<IMongoDatabase> _mockDb;
        private readonly RoomsController _controller;

        public RoomsControllerTests()
        {
            _mockDb = new Mock<IMongoDatabase>();
            _controller = TestAccess.SignedIn(new RoomsController(_mockDb.Object, TestAccess.Scope(1, -1).Object));
        }

        // Only 0 (not given) is invalid: negative ids are real properties (the guest demo property is -1)
        [Fact]
        public async Task GetByProperty_MissingPropertyId_ReturnsBadRequest()
        {
            // Act
            var result = await _controller.GetByProperty(0);

            // Assert
            var badRequestResult = Assert.IsType<BadRequestObjectResult>(result);
            Assert.Equal("propertyId is required", badRequestResult.Value);

            // The Mongo database should never be queried for an invalid propertyId
            _mockDb.Verify(db => db.GetCollection<MongoDB.Bson.BsonDocument>(It.IsAny<string>(), null), Times.Never);
        }

        [Fact]
        public async Task GetByProperty_PropertyTheUserHasNoAccessTo_IsRefused_WithoutQuerying()
        {
            var result = await _controller.GetByProperty(99);

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            _mockDb.Verify(db => db.GetCollection<MongoDB.Bson.BsonDocument>(It.IsAny<string>(), null), Times.Never);
        }

        [Fact]
        public async Task GetAvailability_ReturnsFreeRoomsFromTheQuery()
        {
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(
                    It.Is<GetRoomAvailabilityQuery>(q => q.PropertyId == 1
                        && q.CheckIn == new DateTime(2030, 1, 10, 0, 0, 0, DateTimeKind.Utc)
                        && q.CheckOut == new DateTime(2030, 1, 12, 0, 0, 0, DateTimeKind.Utc)),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<AvailableRoom> { new("101", "Sea View", "Double", 2, 120.5) });

            var result = await _controller.GetAvailability(mediator.Object, 1, "2030-01-10", "2030-01-12");

            var ok = Assert.IsType<OkObjectResult>(result);
            var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
            Assert.Contains("\"roomCode\":\"101\"", json);
            Assert.Contains("\"pricePerNight\":120.5", json);
        }

        [Fact]
        public async Task GetAvailability_PropertyTheUserHasNoAccessTo_Returns403_WithoutQuerying()
        {
            var mediator = new Mock<IMediator>();

            var result = await _controller.GetAvailability(mediator.Object, 99, "2030-01-10", "2030-01-12");

            Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
            mediator.Verify(m => m.Send(It.IsAny<GetRoomAvailabilityQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData(0, "2030-01-10", "2030-01-12")]   // property missing
        [InlineData(1, null, "2030-01-12")]            // check-in missing
        [InlineData(1, "10/01/2030", "2030-01-12")]    // not yyyy-MM-dd
        [InlineData(1, "2030-01-12", "2030-01-10")]    // check-out before check-in
        [InlineData(1, "2030-01-10", "2030-01-10")]    // zero nights
        [InlineData(1, "2030-01-01", "2030-06-01")]    // longer than 60 nights
        public async Task GetAvailability_InvalidInput_Returns400_WithoutQuerying(int propertyId, string? checkIn, string? checkOut)
        {
            var mediator = new Mock<IMediator>();

            var result = await _controller.GetAvailability(mediator.Object, propertyId, checkIn, checkOut);

            Assert.IsType<BadRequestObjectResult>(result);
            mediator.Verify(m => m.Send(It.IsAny<GetRoomAvailabilityQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
