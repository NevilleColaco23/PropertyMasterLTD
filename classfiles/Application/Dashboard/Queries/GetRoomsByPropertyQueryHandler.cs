using MediatR;
using MongoDB.Driver;
using MongoDB.Bson;
using PropertyMaster.Application.Dashboard.DTOs;

namespace PropertyMaster.Application.Dashboard.Queries
{
    /// <summary>
    /// Query handler to get rooms for room planner
    /// </summary>
    public class GetRoomsByPropertyQueryHandler : IRequestHandler<GetRoomsByPropertyQuery, List<GetRoomListDTO>>
    {
        private readonly IMongoDatabase _database;

        public GetRoomsByPropertyQueryHandler(IMongoDatabase database)
        {
            _database = database;
        }

        public async Task<List<GetRoomListDTO>> Handle(GetRoomsByPropertyQuery request, CancellationToken cancellationToken)
        {
            try
            {
                var roomsCollection = _database.GetCollection<BsonDocument>(MongoCollections.RoomCollection);

                // Create MongoDB query
                var mongoQuery = new GetRoomsMongoQuery(
                    request.UserId,
                    request.PropertyIds,
                    request.ActiveOnly
                );

                // Execute aggregation pipeline
                var pipelineStages = mongoQuery.BsonPipeline.Select(stage => (BsonDocument)stage).ToArray();
                var roomDocs = await roomsCollection
                    .Aggregate<BsonDocument>(pipelineStages)
                    .ToListAsync(cancellationToken);

                // Map BsonDocument to DTO
                var rooms = new List<GetRoomListDTO>();
                foreach (var doc in roomDocs)
                {
                    // Helper function to safely get nullable int
                    int? GetNullableInt(BsonDocument document, string fieldName)
                    {
                        if (!document.Contains(fieldName)) return null;
                        var value = document.GetValue(fieldName, BsonNull.Value);
                        return value.IsBsonNull ? null : (int?)value.AsInt32;
                    }

                    // Helper function to safely get nullable decimal
                    decimal? GetNullableDecimal(BsonDocument document, string fieldName)
                    {
                        if (!document.Contains(fieldName)) return null;
                        var value = document.GetValue(fieldName, BsonNull.Value);
                        return value.IsBsonNull ? null : (decimal?)value.ToDecimal();
                    }

                    rooms.Add(new GetRoomListDTO
                    {
                        Id = doc["_id"].ToString(),
                        RoomId = doc.GetValue("roomId", 0).AsInt32,
                        RoomNumber = doc.GetValue("roomNumber", "").AsString,
                        RoomName = doc.GetValue("roomName", "").AsString,
                        RoomType = doc.GetValue("roomType", "Standard").AsString,
                        PropertyId = doc.GetValue("propertyId", 0).AsInt32,
                        PropertyName = doc.GetValue("propertyName", "Unknown").AsString,
                        Floor = GetNullableInt(doc, "floor"),
                        Capacity = GetNullableInt(doc, "capacity"),
                        Status = doc.GetValue("status", "Available").AsString,
                        Amenities = doc.GetValue("amenities", new BsonArray()).AsBsonArray
                            .Select(a => a.AsString)
                            .ToList(),
                        PricePerNight = GetNullableDecimal(doc, "pricePerNight"),
                        IsActive = doc.GetValue("isActive", true).ToBoolean()
                    });
                }

                return rooms;
            }
            catch (Exception ex)
            {
                // Log error and return empty list
                Console.Error.WriteLine($"Room planner query failed: {ex}");
                return new List<GetRoomListDTO>();
            }
        }
    }
}
