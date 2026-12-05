using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.RoomBlocks
{
    /// <summary>Active blocks overlapping [StartDate, EndDate], for the given properties.</summary>
    public class GetRoomBlocksQuery : IRequest<List<RoomBlockDto>>
    {
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public List<int> PropertyIds { get; set; } = new();
    }

    public class GetRoomBlocksQueryHandler : IRequestHandler<GetRoomBlocksQuery, List<RoomBlockDto>>
    {
        private readonly IMongoDatabase _database;

        public GetRoomBlocksQueryHandler(IMongoDatabase database) => _database = database;

        public async Task<List<RoomBlockDto>> Handle(GetRoomBlocksQuery request, CancellationToken cancellationToken)
        {
            var f = Builders<BsonDocument>.Filter;
            var filters = new List<FilterDefinition<BsonDocument>>
            {
                f.Ne("status", RoomBlockAvailability.Removed),
                f.Lte("startDate", request.EndDate),
                f.Gte("endDate", request.StartDate)
            };
            if (request.PropertyIds is { Count: > 0 })
                filters.Add(f.In("propertyId", request.PropertyIds));

            var docs = await _database.GetCollection<BsonDocument>(MongoCollections.RoomBlocksCollection)
                .Find(f.And(filters)).ToListAsync(cancellationToken);

            return docs.Select(d => new RoomBlockDto
            {
                BlockId = d.GetValue("blockId", "").AsString,
                PropertyId = d.GetValue("propertyId", 0).ToInt32(),
                RoomNumber = d.GetValue("roomNumber", "").AsString,
                StartDate = d["startDate"].ToUniversalTime(),
                EndDate = d["endDate"].ToUniversalTime(),
                Reason = d.GetValue("reason", "").AsString
            }).ToList();
        }
    }
}
