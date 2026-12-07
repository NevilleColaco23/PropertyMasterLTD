using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using Moq;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.Rooms;
using PropertyMaster.Domain.Property;
using PropertyMaster.WebApi.API.V1;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class RoomsMasterTests
    {
        // ----- Validation -----

        [Theory]
        [InlineData("", "Deluxe 101", null, null, "room code")]
        [InlineData("12345678901", "Deluxe 101", null, null, "at most 10")]
        [InlineData("101", "", null, null, "room name")]
        [InlineData("101", "Deluxe 101", 0, null, "Sleeps")]
        [InlineData("101", "Deluxe 101", 51, null, "Sleeps")]
        [InlineData("101", "Deluxe 101", 2, -1.0, "nightly rate")]
        public void Validate_RefusesBadValues(string code, string name, int? capacity, double? price, string expected) =>
            Assert.Contains(expected, RoomsMasterHandlers.Validate(code, name, null, capacity, price));

        [Fact]
        public void Validate_AcceptsAMinimalRoom_AndAFullOne()
        {
            Assert.Null(RoomsMasterHandlers.Validate("101", "Room 101", null, null, null));
            Assert.Null(RoomsMasterHandlers.Validate("A10", "Garden Suite", "Suite", 4, 250.5));
        }

        [Fact]
        public void RoomCodes_SortNaturally()
        {
            var codes = new List<string> { "10", "2", "A10", "a2", "1" };
            codes.Sort(NaturalComparer.Instance);
            Assert.Equal(new[] { "1", "2", "10", "a2", "A10" }, codes);
        }

        // ----- Property Master saves rooms through the Room class: the new fields must survive that -----

        [Fact]
        public void Room_RoundTrip_KeepsTypeCapacityAndRate_InTheirCamelCaseFields()
        {
            var stored = new BsonDocument
            {
                { "_id", 7 }, { "PropertyId", 1 }, { "RoomCode", "101" }, { "RoomName", "Deluxe" }, { "Active", true },
                { "roomType", "Deluxe" }, { "capacity", 2 }, { "pricePerNight", 120 }
            };

            var room = BsonSerializer.Deserialize<Room>(stored);
            var written = room.ToBsonDocument();

            Assert.Equal("Deluxe", written["roomType"].AsString);
            Assert.Equal(2, written["capacity"].ToInt32());
            Assert.Equal(120.0, written["pricePerNight"].ToDouble());
        }

        [Fact]
        public void Room_WithoutTheNewFields_DoesNotWriteThem()
        {
            var written = new Room(1, "101", "Room 101", true, "").ToBsonDocument();
            Assert.False(written.Contains("roomType"));
            Assert.False(written.Contains("capacity"));
            Assert.False(written.Contains("pricePerNight"));
        }

        // ----- The API: menu access and the property both count -----

        private static RoomsMasterController Controller(Mock<IMediator> mediator, GuestAccess access, params Claim[] claims)
        {
            var accessMock = new Mock<IRoomsMasterAccess>();
            accessMock.Setup(a => a.ForUser(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(access);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:DemoPropertyId"] = "-1" }).Build();
            return new RoomsMasterController(mediator.Object, accessMock.Object, config)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                            claims.Length > 0 ? claims : new[] { new Claim(JwtRegisteredClaimNames.Sub, "19") }, "Bearer"))
                    }
                }
            };
        }

        private static RoomsMasterController.RoomBody Body => new("101", "Room 101", null, 2, 100, true);

        [Fact]
        public async Task List_PropertyOutsideTheUsersAccess_Is403()
        {
            var mediator = new Mock<IMediator>();
            var result = await Controller(mediator, new GuestAccess(true, true, new[] { 1 })).List(18, default);

            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
            mediator.Verify(m => m.Send(It.IsAny<GetRoomsMasterQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Create_ReadOnlyAccess_Is403()
        {
            var mediator = new Mock<IMediator>();
            var result = await Controller(mediator, new GuestAccess(true, false, new[] { 1 })).Create(1, Body, default);

            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
            mediator.Verify(m => m.Send(It.IsAny<SaveRoomCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Create_WriteAccess_SendsTheActingUser()
        {
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<SaveRoomCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new RoomResult(RoomOutcome.Ok, "Room 101 added."));

            var result = await Controller(mediator, new GuestAccess(true, true, new[] { 1 })).Create(1, Body, default);

            Assert.IsType<OkObjectResult>(result);
            mediator.Verify(m => m.Send(It.Is<SaveRoomCommand>(c => c.ActingUserId == 19 && c.PropertyId == 1 && c.Id == null),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Delete_DemoGuest_CannotChangeRooms()
        {
            var mediator = new Mock<IMediator>();
            var result = await Controller(mediator, new GuestAccess(true, true, new[] { -1 }),
                new Claim(JwtRegisteredClaimNames.Sub, "5"), new Claim("role", "Guest")).Delete(3, -1, default);

            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
        }

        [Fact]
        public async Task Save_RefusedByTheHandler_IsA400WithTheReason()
        {
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<SaveRoomCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new RoomResult(RoomOutcome.Invalid, "Room code \"101\" is already used at this property."));

            var result = await Controller(mediator, new GuestAccess(true, true, new[] { 1 })).Update(4, 1, Body, default);

            Assert.IsType<BadRequestObjectResult>(result);
        }
    }
}
