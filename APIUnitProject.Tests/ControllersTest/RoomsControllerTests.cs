using Microsoft.AspNetCore.Mvc;
using Moq;
using MongoDB.Driver;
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
    }
}
