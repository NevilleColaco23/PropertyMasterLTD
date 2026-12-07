using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using PropertyMaster.Application.Bookings;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class RoomOfPropertyTests
    {
        // Room codes such as "101" repeat across properties, so a room is found by property and code together
        [Fact]
        public void Filter_MatchesTheRoomCodeWithinTheProperty()
        {
            var rendered = RoomOfProperty.Filter(3, "101")
                .Render(BsonSerializer.SerializerRegistry.GetSerializer<BsonDocument>(), BsonSerializer.SerializerRegistry);

            Assert.Equal(new BsonDocument { ["PropertyId"] = 3, ["RoomCode"] = "101" }, rendered);
        }
    }
}
