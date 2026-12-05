using MongoDB.Bson;
using MongoDBBackend;

namespace PropertyMaster.Application.Property.PropertyQueries;

/// <summary>
/// Aggregation stage that fills a property's "Rooms" from the Room collection (Room.PropertyId = property _id):
/// active, not-deleted rooms in the shape of GetPropertyDto.RoomDto. A property's rooms are only stored there.
/// </summary>
public static class PropertyRoomsLookup
{
    public static BsonDocument Stage() => new(MongoStages.LOOKUP, new BsonDocument
    {
        { MongoStages.FROM, MongoCollections.RoomCollection },
        { MongoStages.LET, new BsonDocument("propertyId", "$_id") },
        { MongoStages.PIPELINE, new BsonArray
            {
                new BsonDocument(MongoStages.MATCH, new BsonDocument("$expr",
                    new BsonDocument(MongoStages.EQ, new BsonArray { "$PropertyId", "$$propertyId" }))),
                new BsonDocument(MongoStages.MATCH, new BsonDocument
                {
                    { "Active", true },
                    { "IsDeleted", new BsonDocument("$ne", true) }
                }),
                new BsonDocument("$sort", new BsonDocument("_id", 1)),
                new BsonDocument(MongoStages.PROJECT, new BsonDocument
                {
                    { "_id", 1 },
                    { "RoomCode", 1 },
                    { "RoomName", 1 },
                    { "Active", 1 },
                    { "CompanyLogoURL", new BsonDocument("$ifNull", new BsonArray { "$CompanyLogoURL", "" }) }
                })
            }
        },
        { MongoStages.AS, "Rooms" }
    });
}
