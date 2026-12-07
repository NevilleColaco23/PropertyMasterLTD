using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Bookings
{
    /// <summary>
    /// Rooms belong to one property, and room codes such as "101" repeat across properties, so a room is always found
    /// by its property and its code together (Room collection: PropertyId and RoomCode).
    /// </summary>
    public static class RoomOfProperty
    {
        public static FilterDefinition<BsonDocument> Filter(int propertyId, string roomCode)
        {
            var f = Builders<BsonDocument>.Filter;
            return f.And(f.Eq("PropertyId", propertyId), f.Eq("RoomCode", roomCode));
        }
    }
}
