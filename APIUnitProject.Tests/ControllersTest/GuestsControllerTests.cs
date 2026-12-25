using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    public class GuestsControllerTests
    {
        private readonly Mock<IMongoDatabase> _mockDb;
        private readonly Mock<IMongoCollection<BsonDocument>> _guests = new();
        private readonly GuestsController _controller;

        public GuestsControllerTests()
        {
            _mockDb = new Mock<IMongoDatabase>();
            _controller = new GuestsController(_mockDb.Object);
        }

        // Signed in as user 7, whose PropertyAccessList holds property 1 (active) and 2 (inactive)
        private void SignedInWithAccessToProperty1()
        {
            var user = new BsonDocument
            {
                ["_id"] = 7,
                ["PropertyAccessList"] = new BsonArray
                {
                    new BsonDocument { ["Id"] = 1, ["IsActive"] = true },
                    new BsonDocument { ["Id"] = 2, ["IsActive"] = false }
                }
            };
            var users = new Mock<IMongoCollection<BsonDocument>>();
            var cursor = new Mock<IAsyncCursor<BsonDocument>>();
            cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
            cursor.SetupGet(c => c.Current).Returns(new[] { user });
            users.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(cursor.Object);
            _mockDb.Setup(d => d.GetCollection<BsonDocument>("Users", null)).Returns(users.Object);
            _mockDb.Setup(d => d.GetCollection<BsonDocument>("Guests", null)).Returns(_guests.Object);

            _controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "7") }, "test"))
                }
            };
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("a")]
        public async Task Search_QueryTooShortOrEmpty_ReturnsOkWithEmptyList(string? query)
        {
            // Act
            var result = await _controller.Search(query!, 1, 20);

            // Assert
            var okResult = Assert.IsType<OkObjectResult>(result);
            var list = Assert.IsAssignableFrom<System.Collections.Generic.List<object>>(okResult.Value);
            Assert.Empty(list);

            // The Mongo database should never be queried for invalid search terms
            _mockDb.Verify(db => db.GetCollection<MongoDB.Bson.BsonDocument>(It.IsAny<string>(), null), Times.Never);
        }

        [Fact]
        public async Task Search_WithoutAProperty_IsABadRequest()
        {
            Assert.IsType<BadRequestObjectResult>(await _controller.Search("smith", 0));
        }

        [Theory]
        [InlineData(2)]    // access is not active
        [InlineData(9)]    // no access at all
        public async Task Search_InAPropertyTheUserHasNoAccessTo_IsForbidden_AndReadsNoGuests(int propertyId)
        {
            SignedInWithAccessToProperty1();

            var result = Assert.IsType<ObjectResult>(await _controller.Search("smith", propertyId));

            Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
            Assert.Empty(_guests.Invocations);
        }

        [Theory]
        [InlineData(-1, 1)]
        [InlineData(0, 1)]
        [InlineData(20, 20)]
        [InlineData(100000, 50)]
        public async Task Search_ReturnsAtMostFiftyGuests(int requested, int used)
        {
            SignedInWithAccessToProperty1();
            FindOptions<BsonDocument, BsonDocument>? options = null;
            _guests.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .Callback<FilterDefinition<BsonDocument>, FindOptions<BsonDocument, BsonDocument>, CancellationToken>((_, o, _) => options = o)
                .ReturnsAsync(Mock.Of<IAsyncCursor<BsonDocument>>());

            Assert.IsType<OkObjectResult>(await _controller.Search("smith", 1, requested));

            Assert.Equal(used, options!.Limit);
        }

        [Fact]
        public async Task QuickGuest_InAPropertyTheUserHasNoAccessTo_IsForbidden_AndNotSaved()
        {
            SignedInWithAccessToProperty1();

            var result = Assert.IsType<ObjectResult>(await _controller.CreateQuick(
                new GuestsController.QuickGuestRequest { FirstName = "Ann", PropertyId = 9 }));

            Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
            Assert.Empty(_guests.Invocations);
        }

        [Fact]
        public async Task QuickGuest_IsSavedWithItsProperty()
        {
            SignedInWithAccessToProperty1();
            var empty = new Mock<IAsyncCursor<BsonDocument>>();
            _guests.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(empty.Object);
            BsonDocument? saved = null;
            _guests.Setup(c => c.InsertOneAsync(It.IsAny<BsonDocument>(), It.IsAny<InsertOneOptions>(), It.IsAny<CancellationToken>()))
                .Callback<BsonDocument, InsertOneOptions, CancellationToken>((d, _, _) => saved = d).Returns(Task.CompletedTask);

            Assert.IsType<OkObjectResult>(await _controller.CreateQuick(
                new GuestsController.QuickGuestRequest { FirstName = "Ann", PropertyId = 1 }));

            Assert.Equal(1, saved!["propertyId"].AsInt32);
        }

        [Fact]
        public async Task GetById_InAPropertyTheUserHasNoAccessTo_IsForbidden()
        {
            SignedInWithAccessToProperty1();

            var result = Assert.IsType<ObjectResult>(await _controller.GetById(5, 9));

            Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
            Assert.Empty(_guests.Invocations);
        }
    }
}
