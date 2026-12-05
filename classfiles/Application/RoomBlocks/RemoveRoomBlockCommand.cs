using MediatR;
using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.RoomBlocks
{
    public class RemoveRoomBlockCommand : IRequest<bool>
    {
        public string BlockId { get; set; } = string.Empty;
        public int UserId { get; set; }
    }

    /// <summary>Soft-removes a block (status "removed") so there is a record of it.</summary>
    public class RemoveRoomBlockCommandHandler : IRequestHandler<RemoveRoomBlockCommand, bool>
    {
        private readonly IMongoDatabase _database;

        public RemoveRoomBlockCommandHandler(IMongoDatabase database) => _database = database;

        public async Task<bool> Handle(RemoveRoomBlockCommand request, CancellationToken cancellationToken)
        {
            var f = Builders<BsonDocument>.Filter;
            var result = await _database.GetCollection<BsonDocument>(MongoCollections.RoomBlocksCollection).UpdateOneAsync(
                f.And(f.Eq("blockId", request.BlockId), f.Ne("status", RoomBlockAvailability.Removed)),
                Builders<BsonDocument>.Update
                    .Set("status", RoomBlockAvailability.Removed)
                    .Set("removedBy", request.UserId)
                    .Set("removedAt", DateTime.UtcNow),
                cancellationToken: cancellationToken);

            if (result.MatchedCount == 0)
                throw new InvalidOperationException($"Block '{request.BlockId}' not found or already removed");
            return true;
        }
    }
}
